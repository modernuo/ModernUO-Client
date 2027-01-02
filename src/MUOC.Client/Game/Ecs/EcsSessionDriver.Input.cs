#if MUOC_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using MUOC.Game.Managers;
using MUOC.Game.UI.Controls;
using MUOC.Game.UI.Gumps;
using MUOC.Input;
using MUOC.Utility.Logging;
using SDL3;

namespace MUOC.Game
{
    // Text, keys and clicks for gumps, so a script can use a book or a server gump:
    //   click [right]          a press and release at the scripted cursor (mouse <x> <y>)
    //   type <text>            one text input per character to the focused control
    //   paste <file>           the file as one text input, what Ctrl+V gives a text control (the clipboard is not touched)
    //   key <name> [ctrl|shift] SDL key name without SDLK_ (RETURN, BACKSPACE, PAGEDOWN)
    //   bookdump               logs the open book: header, shown page and the text of every page
    internal sealed partial class EcsSessionDriver
    {
        private static bool ExecuteInput(string command, string argument, string[] args)
        {
            Control focus = UIManager.KeyboardFocusControl;

            switch (command)
            {
                case "click":
                    MouseButtonType button = args.Length > 0 && args[0] == "right" ? MouseButtonType.Right : MouseButtonType.Left;
                    Mouse.ButtonPress(button);
                    Mouse.Update();
                    UIManager.OnMouseButtonDown(button);
                    UIManager.OnMouseButtonUp(button);
                    Mouse.ButtonRelease(button);
                    Log.Info($"[ECS] ui click {button} at {Mouse.Position.X},{Mouse.Position.Y}: {UIManager.MouseOverControl?.GetType().Name ?? "nothing"}");

                    return true;

                case "type":
                    foreach (char c in argument)
                    {
                        focus?.InvokeTextInput(c.ToString());
                    }

                    Log.Info($"[ECS] ui type: {argument.Length} characters to {focus?.GetType().Name ?? "nothing"}");

                    return true;

                case "paste":
                    string text = File.ReadAllText(argument);
                    focus?.InvokeTextInput(text);
                    Log.Info($"[ECS] ui paste: {text.Length} characters to {focus?.GetType().Name ?? "nothing"}");

                    return true;

                case "key" when args.Length > 0 && Enum.TryParse("SDLK_" + args[0], true, out SDL.SDL_Keycode key):
                    SDL.SDL_Keymod mod = args.Contains("ctrl") ? SDL.SDL_Keymod.SDL_KMOD_CTRL
                        : args.Contains("shift") ? SDL.SDL_Keymod.SDL_KMOD_SHIFT
                        : SDL.SDL_Keymod.SDL_KMOD_NONE;
                    focus?.InvokeKeyDown(key, mod);
                    Log.Info($"[ECS] ui key {args[0]} to {focus?.GetType().Name ?? "nothing"}");

                    return true;

                case "bookdump":
                    DumpBook();

                    return true;

                default:
                    return false;
            }
        }

        private static void DumpBook()
        {
            ModernBookGump book = UIManager.Gumps.OfType<ModernBookGump>().FirstOrDefault(g => !g.IsDisposed);

            if (book == null)
            {
                Log.Info("[ECS] book: none open");

                return;
            }

            StbTextBox[] header = book.Children.OfType<StbTextBox>().ToArray();
            BookPages pages = book.Pages;
            Log.Info($"[ECS] book 0x{book.LocalSerial:X8}: title '{header[0].Text}' author '{header[1].Text}' editable {book.IsEditable} "
                + $"pages {book.BookPageCount} shown {book.ActivePage} dirty {pages.Dirty} conflict {pages.Conflict} layout {pages.Document != null}");

            for (int i = 0; i < pages.Count; i++)
            {
                if (pages.Original(i).Any(row => row.Length > 0))
                {
                    Log.Info($"[ECS] book received page {i + 1}: {string.Join("|", pages.Original(i))}");
                }
            }

            if (pages.Document is { } document)
            {
                foreach (var (row, i) in document.Rows.Select((row, i) => (row, i)))
                {
                    if (row.Length > 0)
                    {
                        Log.Info($"[ECS] book page {i / pages.Lines + 1} row {i % pages.Lines + 1}: {document.Text.Substring(row.Start, row.Length)}");
                    }
                }
            }
        }
    }
}
#endif
