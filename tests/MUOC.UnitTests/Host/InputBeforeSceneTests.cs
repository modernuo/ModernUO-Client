using System;
using System.Reflection;
using MUOC.Game.Scenes;
using MUOC.UnitTests.Ecs;
using Xunit;
using static SDL3.SDL;

namespace MUOC.UnitTests.Host
{
    /// <summary>
    /// SDL_SetEventFilter passes what is already queued through the filter: a key or click from while the graphics started
    /// comes before the first scene. It ended the client on Linux with the Compatibility renderer.
    /// </summary>
    [Collection(nameof(FunnelCheckCollection))]
    public unsafe class InputBeforeSceneTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        private static GameController Controller()
        {
            GameController game = GameController.CreateForTests(new UltimaOnline());
            typeof(GameController).GetField("_displaySettle", Fields).SetValue(game, new DisplaySettle()); // the constructor has not run

            return game;
        }

        private static bool Filter(GameController game, SDL_EventType type)
        {
            var filter = typeof(GameController).GetMethod("HandleSdlEvent", Fields).CreateDelegate<SDL_EventFilter>(game);
            byte* text = stackalloc byte[] { (byte)'a', 0 };
            SDL_Event e = default;
            e.type = (uint)type;

            if (type == SDL_EventType.SDL_EVENT_TEXT_INPUT)
            {
                e.text.text = text;
            }
            else if (type is SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP)
            {
                e.button.button = 1;
            }

            return filter(IntPtr.Zero, &e);
        }

        [Theory]
        [InlineData(SDL_EventType.SDL_EVENT_KEY_DOWN)]
        [InlineData(SDL_EventType.SDL_EVENT_KEY_UP)]
        [InlineData(SDL_EventType.SDL_EVENT_TEXT_INPUT)]
        [InlineData(SDL_EventType.SDL_EVENT_MOUSE_MOTION)]
        [InlineData(SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN)]
        [InlineData(SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP)]
        [InlineData(SDL_EventType.SDL_EVENT_MOUSE_WHEEL)]
        public void Input_before_the_first_scene_is_passed_on(SDL_EventType type)
        {
            GameController game = Controller();

            Assert.True(Filter(game, type));
        }

        [Fact]
        public void With_a_scene_a_key_reaches_it()
        {
            GameController game = Controller();
            var scene = new KeyScene();
            game.SetSceneForTests(scene);

            Assert.True(Filter(game, SDL_EventType.SDL_EVENT_KEY_DOWN));
            Assert.Equal(1, scene.Keys);
        }

        private sealed class KeyScene : Scene
        {
            public int Keys;

            internal override void OnKeyDown(SDL_KeyboardEvent e) => Keys++;
        }
    }
}
