// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;

namespace MUOC.Network
{
    sealed class NetStatistics
    {
        private readonly NetClient _socket;
        private uint _lastTotalBytesReceived, _lastTotalBytesSent, _lastTotalPacketsReceived, _lastTotalPacketsSent;
        private byte _pingIdx;

        private readonly uint[] _pings = new uint[5];
        private uint _startTickValue, _statisticsTimer;


        public NetStatistics(NetClient socket)
        {
            _socket = socket;
        }


        public DateTime ConnectedFrom { get; set; }

        public uint TotalBytesReceived { get; set; }

        public uint TotalBytesSent { get; set; }

        public uint TotalPacketsReceived { get; set; }

        public uint TotalPacketsSent { get; set; }

        public uint DeltaBytesReceived { get; private set; }

        public uint DeltaBytesSent { get; private set; }

        public uint DeltaPacketsReceived { get; private set; }

        public uint DeltaPacketsSent { get; private set; }

        public uint Ping
        {
            get
            {
                byte count = 0;
                uint sum = 0;

                for (byte i = 0; i < 5; i++)
                {
                    if (_pings[i] != 0)
                    {
                        count++;
                        sum += _pings[i];
                    }
                }

                if (count == 0)
                {
                    return 0;
                }

                return sum / count;
            }
        }

        public void PingReceived(byte idx)
        {
            _pings[idx % _pings.Length] = Time.Ticks - _startTickValue;
#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.PingHandled(this, idx, _pings[idx % _pings.Length], Ping);
#endif
        }

        public void SendPing()
        {
            if (!_socket.IsConnected)
            {
                return;
            }

#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.PingCreated(this, _socket.ConnectionGeneration, _pingIdx);
#endif
            _startTickValue = Time.Ticks;
            _socket.Send_Ping(_pingIdx);
            _pingIdx = (byte)((_pingIdx + 1) % _pings.Length);
        }

        public void Reset()
        {
#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.PingReset(this);
#endif
            _startTickValue = 0;
            ConnectedFrom = DateTime.MinValue;
            _lastTotalBytesReceived = _lastTotalBytesSent = _lastTotalPacketsReceived = _lastTotalPacketsSent = 0;
            TotalBytesReceived = TotalBytesSent = TotalPacketsReceived = TotalPacketsSent = 0;
            DeltaBytesReceived = DeltaBytesSent = DeltaPacketsReceived = DeltaPacketsSent = 0;
        }

        public void Update()
        {
            if (_statisticsTimer > Time.Ticks) return;

            _statisticsTimer = Time.Ticks + 500;

            DeltaBytesReceived = TotalBytesReceived - _lastTotalBytesReceived;
            DeltaBytesSent = TotalBytesSent - _lastTotalBytesSent;
            DeltaPacketsReceived = TotalPacketsReceived - _lastTotalPacketsReceived;
            DeltaPacketsSent = TotalPacketsSent - _lastTotalPacketsSent;
            _lastTotalBytesReceived = TotalBytesReceived;
            _lastTotalBytesSent = TotalBytesSent;
            _lastTotalPacketsReceived = TotalPacketsReceived;
            _lastTotalPacketsSent = TotalPacketsSent;
        }

        public override string ToString()
        {
            return $"Packets:\n >> {DeltaPacketsReceived}\n << {DeltaPacketsSent}\nBytes:\n >> {GetSizeAdaptive(DeltaBytesReceived)}\n << {GetSizeAdaptive(DeltaBytesSent)}";
        }

        public static string GetSizeAdaptive(long bytes)
        {
            Span<char> buffer = stackalloc char[48];
            FormatSizeAdaptive(bytes, buffer, out int written);

            return buffer.Slice(0, written).ToString();
        }

        // GetSizeAdaptive's text written into a buffer (48 chars always fit), for the refreshing network stats gump (G2)
        public static void FormatSizeAdaptive(long bytes, Span<char> destination, out int written)
        {
            decimal num = bytes;
            string arg = "B";

            if (!(num < 1024m))
            {
                arg = "KB";
                num /= 1024m;

                if (!(num < 1024m))
                {
                    arg = "MB";
                    num /= 1024m;

                    if (!(num < 1024m))
                    {
                        arg = "GB";
                        num /= 1024m;
                    }
                }
            }

            written = 0;
            MUOC.Game.UI.UiFormat.Put(destination, ref written, Math.Round(num, 2), "0.##");
            MUOC.Game.UI.UiFormat.Put(destination, ref written, " ");
            MUOC.Game.UI.UiFormat.Put(destination, ref written, arg);
        }
    }
}