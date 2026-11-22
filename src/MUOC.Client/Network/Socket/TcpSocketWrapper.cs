// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Net;
using System.Net.Sockets;
using MUOC.Loop;
using MUOC.Utility.Logging;

namespace MUOC.Network.Socket;

sealed class TcpSocketWrapper : SocketWrapper
{
    private TcpClient _socket;

    // event loop: WSAEventSelect has put the socket in non-blocking mode for good (it cannot be switched back while the
    // association lasts), so reads skip the blocking toggle and sends go round WouldBlock themselves.
    private bool _eventSelect;

    public override bool IsConnected => _socket?.Client?.Connected ?? false;

    public override EndPoint LocalEndPoint => _socket?.Client?.LocalEndPoint;


    public override void Connect(Uri uri)
    {
        if (IsConnected)
            return;

        _socket = new TcpClient();
        _socket.NoDelay = true;

        try
        {
            _socket.Connect(uri.Host, uri.Port);

            if (!IsConnected)
            {
                InvokeOnError(SocketError.NotConnected);

                return;
            }

            InvokeOnConnected();
        }
        catch (SocketException socketEx)
        {
            Log.Error($"error while connecting {socketEx}");
            InvokeOnError(socketEx.SocketErrorCode);
        }
        catch (Exception ex)
        {
            Log.Error($"error while connecting {ex}");
            InvokeOnError(SocketError.SocketError);
        }
    }

    public override void Send(byte[] buffer, int offset, int count)
    {
        if (_eventSelect)
        {
            SendNonBlocking(buffer, offset, count);

            return;
        }

        var stream = _socket.GetStream();
        stream.Write(buffer, offset, count);
        stream.Flush();
    }

    public override void Send(ReadOnlySpan<byte> data)
    {
        if (_eventSelect)
        {
            SendNonBlocking(data);

            return;
        }

        var stream = _socket.GetStream();
        stream.Write(data);
        stream.Flush();
    }

    private void SendNonBlocking(ReadOnlySpan<byte> data)
    {
        var client = _socket.Client;
        long deadline = Environment.TickCount64 + 5000;

        while (!data.IsEmpty)
        {
            int sent = client.Send(data, SocketFlags.None, out var error);

            if (error == SocketError.Success)
            {
                data = data.Slice(sent);

                continue;
            }

            if (error != SocketError.WouldBlock || Environment.TickCount64 - deadline > 0)
            {
                throw new SocketException((int)(error == SocketError.WouldBlock ? SocketError.TimedOut : error));
            }

            client.Poll(100_000, SelectMode.SelectWrite);
        }
    }

    // The socket is non-blocking: a full send buffer returns WouldBlock, so wait for it to drain (up to 5 s in all) and go on.
    private void SendNonBlocking(byte[] buffer, int offset, int count)
    {
        var client = _socket.Client;
        long deadline = Environment.TickCount64 + 5000;

        while (count > 0)
        {
            int sent = client.Send(buffer, offset, count, SocketFlags.None, out var error);

            if (error == SocketError.Success)
            {
                offset += sent;
                count -= sent;

                continue;
            }

            if (error != SocketError.WouldBlock || Environment.TickCount64 - deadline > 0)
            {
                throw new SocketException((int)(error == SocketError.WouldBlock ? SocketError.TimedOut : error));
            }

            client.Poll(100_000, SelectMode.SelectWrite);
        }
    }

    public override bool TryEventSelect(IntPtr evt)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var client = _socket?.Client;

        if (client == null || !client.Connected)
        {
            return false;
        }

        try
        {
            if (LoopWin32.WSAEventSelect(client.Handle, evt, LoopWin32.FD_READ | LoopWin32.FD_CLOSE) != 0)
            {
                Log.Warn($"event loop: WSAEventSelect failed ({System.Runtime.InteropServices.Marshal.GetLastPInvokeError()})");

                return false;
            }
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        _eventSelect = true;

        return true;
    }

    // Linux epoll and the macOS kqueue watch the fd as it is; the reads already go through Poll and a non-blocking Receive,
    // and sends stay blocking, so the socket's mode is left alone.
    public override bool TryGetPollFd(out int fd)
    {
        fd = -1;

        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var client = _socket?.Client;

        if (client == null || !client.Connected)
        {
            return false;
        }

        try
        {
            // on Unix the handle is the file descriptor
            fd = (int)client.Handle;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        return fd >= 0;
    }

    public override int Available
    {
        get
        {
            try
            {
                return _socket?.Client?.Available ?? 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    // Never blocks. The socket stays in blocking mode because sends go through NetworkStream, which rejects a non-blocking
    // socket, so a read is either bounded by what Available says is queued (cannot block), or, when nothing is queued but the
    // socket reports readable (a FIN or an error, or a spurious wake-up), a one-byte probe with the socket switched to
    // non-blocking for that call only.
    public override int Read(byte[] buffer) => Read(buffer, buffer.Length);

    public override int Read(byte[] buffer, int count)
    {
        count = Math.Min(count, buffer.Length);

        var client = _socket?.Client;

        if (client == null || !client.Connected)
            return 0;

        try
        {
            var queued = client.Available;

            if (queued > 0)
            {
                var read = client.Receive(buffer, 0, Math.Min(count, queued), SocketFlags.None, out var error);

                return Finish(read, error);
            }

            if (!client.Poll(0, SelectMode.SelectRead))
                return 0;

            if (_eventSelect)
            {
                // already non-blocking (WSAEventSelect)
                var probed = client.Receive(buffer, 0, 1, SocketFlags.None, out var probeError);

                return Finish(probed, probeError);
            }

            client.Blocking = false;

            try
            {
                var read = client.Receive(buffer, 0, 1, SocketFlags.None, out var error);

                return Finish(read, error);
            }
            finally
            {
                client.Blocking = true;
            }
        }
        catch (ObjectDisposedException)
        {
            return 0;
        }
    }

    private int Finish(int read, SocketError error)
    {
        if (error == SocketError.WouldBlock || error == SocketError.Interrupted)
            return 0; // nothing there after all (a spurious readiness)

        if (error != SocketError.Success)
        {
            InvokeOnError(error);
            Disconnect();

            return 0;
        }

        if (read <= 0)
        {
            InvokeOnDisconnected();
            Disconnect();

            return 0;
        }

        return read;
    }

    public override void Disconnect()
    {
        _socket?.Close();
        Dispose();
    }

    public override void Dispose()
    {
        _socket?.Dispose();
    }
}