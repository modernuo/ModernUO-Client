"""The G1 evidence plan must retain each staff reply before moving on."""
import unittest
from pathlib import Path

PLAN = Path(__file__).with_name("checker-replies.txt")

class ReplyPlanTests(unittest.TestCase):
    def test_every_burst_hue_and_delete_dumps_replies(self):
        lines = PLAN.read_text().splitlines()
        actions = [i for i, line in enumerate(lines) if line in ("say [set hue 33", "say [delete")]
        self.assertEqual(6, len(actions))
        for start in actions:
            end = next((i for i in range(start + 1, len(lines))
                        if lines[i].startswith(("say ", "pick ", "shot "))), len(lines))
            block = lines[start:end]
            self.assertIn("target held", block)
            self.assertIn("journal 100", block, msg=lines[start])
            self.assertGreater(block.index("journal 100"), block.index("target held"))

    def test_mutations_exercise_dense_resident_admission(self):
        location = None
        count = 0
        for line in PLAN.read_text().splitlines():
            if line.startswith("say [go "):
                location = line
            if line.startswith("say [add Static "):
                self.assertEqual("say [go 5156 2150", location)
                count += 1
        self.assertEqual(3, count)

    def test_review_shots_are_preserved(self):
        shots = [s[5:] for s in PLAN.read_text().splitlines() if s.startswith("shot ")]
        self.assertEqual(19, len(shots))
        self.assertEqual(19, len(set(shots)))
        self.assertIn("burst-cleaned", shots)
        self.assertIn("restored-resident-normal", shots)

if __name__ == "__main__":
    unittest.main()
