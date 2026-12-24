using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

// Danger rows for what a colony could lose without being told: a pawn bleeding on its feet.
internal static partial class Program
{
    private const int HalfDayTicks = 30000;

    private static void RegisterDangerGapChecks()
    {
        Test("DG1_bleed_level", CheckBleedLevel);
        Test("DG2_bleed_row", CheckBleedRow);
    }

    private static void CheckBleedLevel()
    {
        Check(LevelOf("BleedLevel", DayTicks - 1) == "Major", "bleeding to death within a day is major");
        Check(LevelOf("BleedLevel", DayTicks) == "Minor", "a whole day away is minor");
        Check(LevelOf("BleedLevel", new object[] { null }) == "Minor", "bleeding that will not kill is minor");
    }

    private static void CheckBleedRow()
    {
        object snapshot = NewRead("DangerSnapshot");
        AddPrivate(snapshot, "bleeders", "Bleeder", "Pawn", PinPawn("Scratched", PinPawnNumber), "TicksLeft", null);
        AddPrivate(snapshot, "bleeders", "Bleeder", "Pawn", PinPawn("Jesse", PinSecondPawnNumber), "TicksLeft", HalfDayTicks);
        string rows = RowsJson(snapshot);
        Check(rows.Contains("\"code\":\"bleeding\",\"severity\":\"major\""), "the soonest to die sets the level: " + rows);
        Check(rows.IndexOf("Jesse", StringComparison.Ordinal) < rows.IndexOf("Scratched", StringComparison.Ordinal), "the soonest to die is named first: " + rows);
        Check(rows.Contains("\"ticksToBleedOut\":" + HalfDayTicks), "the row says how long is left: " + rows);
    }
}
