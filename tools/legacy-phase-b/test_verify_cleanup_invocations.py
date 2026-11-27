import tempfile
import unittest
import json
from pathlib import Path
import importlib.util
spec = importlib.util.spec_from_file_location("verify_cleanup", Path(__file__).with_name("verify_cleanup_invocations.py"))
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
verify = module.verify

NAMES = ("PhaseB-G1-Burst", "PhaseB-G2-Mixed")

class CleanupTests(unittest.TestCase):
    def run_log(self, stale=False, nonzero=False, error=False, resets=True, reset_counts=(1, 1, 1), repeat_missing=False):
        history = ["System: Nothing was found to use this command on.", "System: There are 0 matching objects."]
        lines = []
        def dump():
            lines.append("[ECS] driver> journal 100")
            lines.extend("[ECS] journal " + s for s in history[-100:])
        dump()
        for name in NAMES:
            for action in ("delete", "count"):
                lines.append(f"[ECS] driver> say [global {action} where Static Name = {name}")
                if not stale:
                    history.append("System: Nothing was found to use this command on." if action == "delete" else
                                   "System: There are 4 matching objects." if nonzero and name == NAMES[1] else
                                   "System: There are 0 matching objects.")
                    history.append("a llama: noise")
                dump()
        if resets:
            for command, reply in [
                ("[BenchFx stop", "BenchFx stopped."),
                ("[BenchFx champ clear", "0 tracked gold deleted."),
                ("[self set cantwalk false", "Property has been set."),
                ("[self set map Felucca", "Property has been set."),

            ]:
                lines.append("[ECS] driver> say " + command)
                history.append("System: " + reply)
                history.append("a llama: noise")
                dump()
        if resets:
            for location, count in zip(("1495 1629", "4462 1169", "5156 2150"), reset_counts):
                lines.append("[ECS] driver> say [go " + location)
                dump()
                lines.append("[ECS] driver> say [screen set cantwalk false where basecreature")
                history.extend(["System: Property has been set."] * count)
                history.append("a llama: noise")
                dump()
        if repeat_missing:
            lines.append("[ECS] driver> say [go 1495 1629")
            dump()
            lines.append("[ECS] driver> say [screen set cantwalk false where basecreature")
            dump()
        if error:
            lines.append("System: That is not a valid command.")
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            (root / "cleanup-items.log").write_text(chr(10).join(lines))
            (root / "cleanup-items.status.json").write_text(json.dumps({"rc": 0, "timed_out": False}))
            return verify(root)["pass_cleanup"]

    def test_fresh_replies_survive_npc_speech(self):
        self.assertTrue(self.run_log())

    def test_stale_success_does_not_prove_current_command(self):
        self.assertFalse(self.run_log(stale=True))

    def test_second_count_cannot_borrow_first_zero(self):
        self.assertFalse(self.run_log(nonzero=True))

    def test_driver_success_does_not_hide_server_rejection(self):
        self.assertFalse(self.run_log(error=True))

    def test_missing_reset_replies_fail_preflight(self):
        self.assertFalse(self.run_log(resets=False))

    def test_britain_cannot_supply_bank_or_ls_replies(self):
        self.assertFalse(self.run_log(reset_counts=(3, 0, 0)))

    def test_each_missing_location_fails_even_with_extra_other_replies(self):
        for counts in ((0, 3, 3), (3, 0, 3), (3, 3, 0)):
            with self.subTest(counts=counts):
                self.assertFalse(self.run_log(reset_counts=counts))

    def test_repeated_invocation_at_same_location_needs_its_own_reply(self):
        self.assertFalse(self.run_log(repeat_missing=True))

    def test_multiple_replies_per_location_are_valid(self):
        self.assertTrue(self.run_log(reset_counts=(3, 2, 4)))

if __name__ == "__main__":
    unittest.main()
