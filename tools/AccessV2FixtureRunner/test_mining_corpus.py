"""Regression checks for interpreting hybrid search trials."""

import unittest

from run_mining_corpus import check_hybrid, parse


class HybridTests(unittest.TestCase):
    def setUp(self):
        self.controls = [{"mode": "ordinary", "success": "True", "cost": "100", "elapsedMs": "12000"}]
        self.row = parse(
            "candidate=narrow readyMs=3000 cost=130\n"
            "mode=hybrid success=True elapsedMs=59980 firstMs=3000 firstCost=130 firstSource=narrow "
            "firstHash=first bestMs=8500 cost=110 source=neural "
            "narrowStatus=feasible narrowEndMs=3000 narrowCost=130 narrowLimit=1000 "
            "neuralStatus=feasible neuralEndMs=8500 neuralCost=110 neuralLimit=130 "
            "ordinaryStatus=deadline ordinaryEndMs=59980 ordinaryLimit=110"
        )

    def test_first_is_available_before_improvement_and_survives_timeout(self):
        check_hybrid(self.row, self.controls)
        self.assertFalse(self.row["meetsBothTargets"])
        self.assertTrue(self.row["withinToleranceByTenSeconds"])
        self.assertEqual(8500, self.row["firstWithinToleranceMs"])
        self.assertEqual(110, self.row["costByTenSeconds"])
        self.assertEqual(10, self.row["finalDeltaPercent"])

    def test_cost_at_tolerance_is_inclusive_but_ten_seconds_is_exclusive(self):
        self.controls[0]["cost"] = "104"
        self.row.update(narrowEndMs="10000", firstMs="10000", neuralEndMs="11500", bestMs="11500")
        check_hybrid(self.row, self.controls)
        self.assertEqual(10000, self.row["firstWithinToleranceMs"])
        self.assertFalse(self.row["withinToleranceByTenSeconds"])

    def test_deadline_cannot_discard_an_incumbent_or_reset_cost_limit(self):
        for change in ({"success": "False"}, {"ordinaryLimit": "130"}, {"neuralLimit": "131"},
                       {"neuralEndMs": "40000", "bestMs": "40000"}, {"cost": "130"}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                check_hybrid({**self.row, **change}, self.controls)

    def test_timeout_uses_named_successful_comparison(self):
        self.controls[0]["success"] = "False"
        self.controls.extend([
            {"mode": name, "success": "True", "cost": str(cost), "elapsedMs": "15000"}
            for name, cost in (("geometry", 150), ("neural", 110))
        ])
        check_hybrid(self.row, self.controls)
        self.assertEqual("neural", self.row["referenceMode"])
        self.assertEqual(0, self.row["finalDeltaPercent"])

    def test_no_feasible_pass_has_no_quality_estimate(self):
        row = parse("mode=hybrid success=False narrowStatus=noProposal neuralStatus=invalid ordinaryStatus=deadline")
        check_hybrid(row, self.controls)
        self.assertNotIn("finalDeltaPercent", row)


if __name__ == "__main__":
    unittest.main()
