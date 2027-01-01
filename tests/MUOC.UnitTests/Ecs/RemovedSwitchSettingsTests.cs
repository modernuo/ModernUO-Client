using System.IO;
using MUOC.Configuration;
using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Ecs
{
    // T9 deletes a switch together with its settings.json key. A settings.json written by an older client still holds the key;
    // Main loads the file through ConfigurationResolver.Load with SettingsJsonContext, which must skip the unknown key and keep
    // the other values.
    public class RemovedSwitchSettingsTests
    {
        // every key T9 removed with its switch (the slices before these removed ecs_owns_scalars, world_update_mobile_system,
        // world_update_active_items, mobile_push_inputs and others the same way)
        private static readonly string[] s_removedKeys =
        {
            "world_sweep_system",
            "world_active_items_system",
            "world_item_anim_system",
            "world_anim_system",
            "world_step_system",
            "ecs_effects",
            "ecs_step_mount_inputs",
            "ecs_item_offset",
            "ecs_boat_steps",
            "ecs_small_fields",
            "ecs_active_items_source",
            "ecs_effect_motion",
            "ecs_effect_endpoints",
            "ecs_effect_sprites",
            "world_tile_index",
            "world_entity_index",
            "ecs_item_draw_row",
            "gpu_ecs_sprites",
            "legacy_ecs_sprites",
            // retired after T9, default on since late October 2026
            "gpu_prepare_skip_baked",
            "gpu_prepare_item_cache",
            "gpu_prepare_item_cache_mixed",
            "gpu_prepare_item_cache_effects",
            "text_skip_expired",
            // baked in after quiet-1115 (render wave)
            "world_fill_diamond",
            "pick_early_reject",
            "item_offset_flag",
            "render_view_reuse",
            "upload_skip_unchanged",
            "ui_render_cache",
            "item_pool",
            // baked in after quiet-1115 (event loop)
            "event_loop",
            "present_on_change",
            "present_on_change_anim_due",
            "event_loop_idle_redraw_ms",
            // baked in after quiet-1118 (world text)
            "text_prune_expired",
            "text_tail_cache",
            // folded into light_occlusion (2026-11-22)
            "light_occlusion_surface_only",
            // baked in after quiet-1123
            "walk_chunk_z",
            "anim_async_turn",
            // baked in 2026-12-05 (block E)
            "display_change_guard",
            "device_lost_survive",
            // baked in 2026-12-06 (prog1201 C10)
            "mobile_frame_cache_128",
            // removed 2026-12-20: never read (fixed_time_step), measured and kept off (page_reserve_topup, prog1201 C9)
            "fixed_time_step",
            "page_reserve_topup",
            // replaced by present_rate_multiple (2026-12-21)
            "motion_above_display_rate"
        };

        [Fact]
        public void A_Settings_File_With_Removed_Switch_Keys_Loads()
        {
            string path = Path.Combine(Path.GetTempPath(), $"cuo-removed-keys-{System.Guid.NewGuid():N}.json");

            try
            {
                var json = new System.Text.StringBuilder("{\n  \"username\": \"tester\",\n");

                foreach (string key in s_removedKeys)
                {
                    json.Append("  \"").Append(key).Append("\": false,\n");
                }

                json.Append("  \"fps\": 144\n}\n");
                File.WriteAllText(path, json.ToString());

                Settings settings = ConfigurationResolver.Load(path, SettingsJsonContext.RealDefault.Settings);

                settings.Should().NotBeNull();
                settings.Username.Should().Be("tester");
                settings.FPS.Should().Be(144);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_Settings_File_With_Light_Occlusion_Surface_Only_Keeps_Light_Occlusion(bool lightOcclusion)
        {
            // light_occlusion_surface_only was folded into light_occlusion: an old file naming both loads, light_occlusion
            // keeps its value
            string path = Path.Combine(Path.GetTempPath(), $"cuo-removed-keys-{System.Guid.NewGuid():N}.json");

            try
            {
                File.WriteAllText(path, "{\n  \"settings_version\": " + Settings.CurrentSettingsVersion + ",\n  \"light_occlusion\": " + (lightOcclusion ? "true" : "false") +
                                        ",\n  \"light_occlusion_surface_only\": true,\n  \"fps\": 144\n}\n");

                Settings settings = ConfigurationResolver.Load(path, SettingsJsonContext.RealDefault.Settings);

                settings.Should().NotBeNull();
                settings.LightOcclusion.Should().Be(lightOcclusion);
                settings.FPS.Should().Be(144);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
