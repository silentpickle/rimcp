using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

// What would make an outsider join (joins), and a prisoner's numbers beside it. The rules are driven with plain values;
// whether the game's menu and tabs agree on a live pawn is in docs/verification.md.
internal static partial class Program
{
    private const string JoinRules = "RiMCP.Read.PawnJoining";
    private const string JoinValues = "RiMCP.Read.JoinStanding";
    private const string LoyalWords = "Unwaveringly loyal";
    private const float HardlyAny = 0.02f;
    private const double LeastShown = 0.1;
    private const float HalfWay = 3.25f;
    private const double HalfWayShown = 3.3;
    private const float NeverRolled = -1f;

    private static void RegisterJoiningChecks()
    {
        Test("JN1_offer_help", CheckOfferHelp);
        Test("JN2_rescue_answers", CheckRescueAnswers);
        Test("JN3_rescue_absent", CheckRescueAbsent);
        Test("JN4_recruit_answers", CheckRecruitAnswers);
        Test("JN5_loyal_rescue", CheckLoyalRescue);
        Test("JN6_wild_people", CheckWildPeople);
        Test("JN7_captive_freed", CheckCaptiveFreed);
        Test("JN8_capture_angers", CheckCaptureAngers);
        Test("JN9_quest_people", CheckQuestPeopleJoin);
        Test("JN10_plain_answers", CheckPlainAnswers);
        Test("JN11_flag_source", CheckJoinFlagSource);
        Test("JN12_tab_resistance", CheckTabResistance);
        Test("JN12_tab_will", CheckTabWill);
        Test("JN13_field_names", CheckCaptiveFields);
        Test("JN14_help_instead", CheckHelpInstead);
    }

    // The answers for someone with the named flags on, as one line; null when the row leaves joins out.
    private static string Joins(params string[] flags)
    {
        object who = Activator.CreateInstance(mod.GetType(JoinValues, true));
        foreach (string flag in flags)
        {
            who.GetType().GetField(flag).SetValue(who, true);
        }
        who.GetType().GetField("Refusal").SetValue(who, flags.Contains("Recruitable") ? null : LoyalWords);
        return JoinText(Invoke(JoinRules, "Answers", who));
    }

    private static string JoinText(object answers)
    {
        return answers == null ? null : string.Join(" ", ((Dictionary<string, object>)answers).Select(way => way.Key + "=" + way.Value));
    }

    private static void CheckOfferHelp()
    {
        string alone = Joins("Outsider", "WantsHelp", "Downed", "Rescuable", "RescuedMayStay", "Recruitable", "Angers");
        Check(alone == "ifHelped=yes", "the game drops every other way for them: " + alone);
        string talk = Joins("Outsider", "WaitsToTalk", "RescuedMayStay");
        Check(talk == "ifTalkedTo=yes", "a stranger who waits to be spoken to: " + talk);
        Check(Joins("Outsider", "WantsHelp", "ForQuest") == "ifHelped=yes", "and a quest doesn't hide it");
    }

    private static void CheckRescueAnswers()
    {
        Check(Joins("Outsider", "Downed", "Rescuable", "RescuedMayStay", "Recruitable") == "ifRescued=maybe ifRecruited=yes", "of no faction");
        Check(Joins("Outsider", "Downed", "Rescuable", "Recruitable", "Angers") == "ifRescued=no ifRecruited=yes captureAngers=True", "of a friendly one");
        Check(Joins("Outsider", "Downed", "Rescuable", "RescuedMayStay", "LeftAfterRescue", "Recruitable") == "ifRescued=no ifRecruited=yes", "someone who recovered once and chose to go");
    }

    private static void CheckRescueAbsent()
    {
        var cases = new Dictionary<string, string>
        {
            { "someone standing", "Outsider,Rescuable,RescuedMayStay,Recruitable" },
            { "an enemy", "Outsider,Downed,RescuedMayStay,Recruitable" },
            { "a prisoner", "Outsider,Downed,Rescuable,RescuedMayStay,Prisoner,Recruitable" },
            { "a slave", "Outsider,Downed,Rescuable,RescuedMayStay,Slave,Recruitable" },
            { "a baby", "Outsider,Downed,Rescuable,RescuedMayStay,Baby,Adoptable" },
        };
        foreach (KeyValuePair<string, string> each in cases)
        {
            string answers = Joins(each.Value.Split(','));
            Check(!answers.Contains("ifRescued"), each.Key + ": " + answers);
        }
        Check(Joins("Outsider", "Baby", "Adoptable", "Downed", "Angers") == "ifAdopted=yes", "a baby is taken in at once");
        Check(Joins("Outsider", "Baby", "Downed", "Angers") == null, "or not at all");
    }

    private static void CheckRecruitAnswers()
    {
        Check(Joins("Outsider", "Recruitable") == "ifRecruited=yes", "a standing raider who could be won over");
        Check(Joins("Outsider") == "ifRecruited=no because=" + LoyalWords, "a loyal one, in the game's words");
        Check(Joins("Outsider", "Prisoner") == "ifRecruited=no because=" + LoyalWords + " ifFreed=no", "and once captured");
        Check(Joins("Outsider", "Prisoner", "Recruitable") == "ifRecruited=yes ifFreed=no", "a prisoner wardens can win over");
    }

    // Loyalty is only asked about when someone is recruited, never when they get up.
    private static void CheckLoyalRescue()
    {
        string answers = Joins("Outsider", "Downed", "Rescuable", "RescuedMayStay");
        Check(answers == "ifRescued=maybe ifRecruited=no because=" + LoyalWords, answers);
    }

    private static void CheckWildPeople()
    {
        Check(Joins("Outsider", "Wild", "RescuedMayStay", "Recruitable") == "ifTamed=maybe", "tamed, not recruited");
        Check(Joins("Outsider", "Wild", "Downed", "Rescuable", "RescuedMayStay", "Recruitable") == "ifRescued=maybe ifTamed=maybe", "and may stay after a rescue");
        Check(Joins("Outsider", "Wild", "Prisoner", "RescuedMayStay", "Recruitable") == "ifTamed=maybe", "in a cell, letting them out only sets them loose");
    }

    private static void CheckCaptiveFreed()
    {
        Check(Joins("Outsider", "Slave", "HomeIsOurs", "Recruitable") == "ifFreed=yes", "a slave whose home is here");
        Check(Joins("Outsider", "Slave", "Recruitable") == "ifFreed=no", "one from elsewhere");
        Check(Joins("Outsider", "Prisoner", "HomeIsOurs", "Recruitable") == "ifFreed=yes", "a colonist under arrest needs no warden's talks");
    }

    private static void CheckCaptureAngers()
    {
        Check(Joins("Outsider", "Angers", "Recruitable") == "ifRecruited=yes captureAngers=True", "a visitor on their feet");
        Check(!Joins("Outsider", "Angers", "Recruitable", "Prisoner").Contains("captureAngers"), "someone already held");
    }

    // Recruiting someone held or visiting for a quest fails it, so only stay speaks of them.
    private static void CheckQuestPeopleJoin()
    {
        Check(Joins("Outsider", "ForQuest", "Prisoner", "Recruitable") == null, "held for a quest");
        Check(Joins("Outsider", "ForQuest", "Downed", "Rescuable", "RescuedMayStay", "Recruitable", "Angers") == null, "visiting for one");
        Check(Joins("Recruitable", "HomeIsOurs") == null && Joins() == null, "the colony's own, an animal or the dead");
    }

    // Over every combination of flags, the row says yes, maybe or no and never a number, and the game's words stand only beside a no.
    private static void CheckPlainAnswers()
    {
        string[] flags = mod.GetType(JoinValues, true).GetFields().Where(field => field.FieldType == typeof(bool)).Select(field => field.Name).ToArray();
        string[] plain = { "yes", "maybe", "no", "True", LoyalWords };
        for (int mask = 0; mask < 1 << flags.Length; mask++)
        {
            string[] on = flags.Where((flag, bit) => (mask >> bit & 1) == 1).ToArray();
            object who = Activator.CreateInstance(mod.GetType(JoinValues, true));
            CheckPlainRow(on, who);
        }

        void CheckPlainRow(string[] on, object who)
        {
            foreach (string flag in on)
            {
                who.GetType().GetField(flag).SetValue(who, true);
            }
            who.GetType().GetField("Refusal").SetValue(who, LoyalWords);
            var row = (Dictionary<string, object>)Invoke(JoinRules, "Answers", who);
            if (row == null)
            {
                return;
            }
            string named = string.Join(",", on) + ": " + JoinText(row);
            Check(row.Count > 0 && row.Values.All(value => plain.Contains(value.ToString())), named);
            Check(!row.ContainsKey("because") || Equals(row["ifRecruited"], "no"), named);
        }
    }

    // The values come from the game's own flags: who was ever a colonist, wild people, and the storyteller's setting.
    private static void CheckJoinFlagSource()
    {
        var wild = new PawnKindDef { defName = "RegressionWildMan" };
        var plain = new PawnKindDef { defName = "RegressionPrisoner" };
        Func<Pawn, string> joins = pawn => JoinText(Invoke(JoinRules, "Describe", pawn, false)) + ";";
        LoadedLanguage spoken = LanguageDatabase.activeLanguage;
        LanguageDatabase.activeLanguage = JoinLanguage();
        try
        {
            string unwavering = WithPrisonerGame(wild, true, () => joins(Stranger(plain, true, 0f)) + joins(Stranger(plain, false, 0f))
                + joins(Stranger(plain, false, PrisonerColonistTicks)) + joins(Stranger(wild, false, 0f)));
            Check(unwavering == "ifRecruited=yes;ifRecruited=no because=Not recruitable;ifRecruited=yes;ifTamed=maybe;", unwavering);
            string wavering = WithPrisonerGame(wild, false, () => joins(Stranger(plain, false, 0f)));
            Check(wavering == "ifRecruited=yes;", "with loyalty switched off: " + wavering);
            Pawn hurt = Stranger(plain, true, 0f);
            hurt.guest.leftAfterRescue = true;
            SetHealthState(hurt, PawnHealthState.Down);
            string downed = WithPrisonerGame(wild, true, () => joins(hurt));
            Check(downed == "ifRecruited=yes;", "nobody can offer a rescue to someone who is on no map: " + downed);
            Pawn dead = Stranger(plain, true, 0f);
            SetHealthState(dead, PawnHealthState.Dead);
            Check(WithPrisonerGame(wild, true, () => joins(dead)) == ";", "the dead join nobody");
        }
        finally
        {
            LanguageDatabase.activeLanguage = spoken;
        }
    }

    // Rescue is refused for someone who only waits to be helped, and the refusal says what to do instead.
    private static void CheckHelpInstead()
    {
        LoadedLanguage spoken = LanguageDatabase.activeLanguage;
        LanguageDatabase.activeLanguage = JoinLanguage();
        try
        {
            Pawn waiting = Stranger(new PawnKindDef(), true, 0f);
            waiting.Name = new NameSingle("Ann");
            Func<object> instead = () => Invoke(OrderService, "HelpInstead", waiting);
            waiting.guest.guestStatusInt = GuestStatus.Guest;
            Check(instead() == null, "anyone else keeps the usual reason");
            SetSightField(waiting.mindState, "willJoinColonyIfRescuedInt", true);
            string text = (string)instead();
            Check(text.Contains("'Offer help'") && text.Contains("Ann joins at once") && text.Contains("choose_pawn_action"), text);
            waiting.guest.guestStatusInt = GuestStatus.Prisoner;
            Check(((string)instead()).Contains("'Free prisoner'"), "someone's prisoner is freed: " + instead());
            Check(Invoke(OrderService, "HelpInstead", new object[] { null }) == null, "something that is no person");
        }
        finally
        {
            LanguageDatabase.activeLanguage = spoken;
        }
    }

    // A living person of no faction, on no map.
    private static Pawn Stranger(PawnKindDef kind, bool recruitable, float colonistTicks)
    {
        Pawn pawn = PrisonerPawn(kind, recruitable, colonistTicks);
        Pawn body = HealthPawn();
        pawn.def = body.def;
        pawn.def.race.intelligence = Intelligence.Humanlike;
        pawn.health = body.health;
        pawn.mindState = Blank<Verse.AI.Pawn_MindState>();
        return pawn;
    }

    private static LoadedLanguage JoinLanguage()
    {
        LoadedLanguage language = PlainLanguage();
        var words = new Dictionary<string, string> { { "UnrecruitableNoFaction", "not recruitable" }, { "OfferHelp", "Offer help" }, { "FreePrisoner", "Free prisoner" } };
        foreach (KeyValuePair<string, string> word in words)
        {
            language.keyedReplacements.Add(word.Key, new LoadedLanguage.KeyedReplacement { key = word.Key, value = word.Value });
        }
        return language;
    }

    // The Prisoner tab never lets a resistance that is left read as nothing, and gives none to someone who can't be recruited.
    private static void CheckTabResistance()
    {
        Func<float, bool, object> resistance = (left, shown) => Invoke("RiMCP.Read.PawnDetails", "Resistance", left, shown);
        Check(Equals(resistance(HardlyAny, true), LeastShown), "a trace of it shows as the least there is: " + resistance(HardlyAny, true));
        Check(Equals(resistance(0f, true), 0d), "none is none");
        Check(Equals(resistance(HalfWay, true), HalfWayShown), "one decimal, rounded as the tab does: " + resistance(HalfWay, true));
        Check(resistance(HalfWay, false) == null, "loyal or wild: no number");
    }

    private static void CheckTabWill()
    {
        Func<float, bool, object> will = (left, shown) => Invoke("RiMCP.Read.PawnDetails", "Will", left, shown);
        Check(Equals(will(HalfWay, true), HalfWayShown), "one decimal: " + will(HalfWay, true));
        Check(Equals(will(0f, true), 0d), "a broken will is 0");
        Check(will(NeverRolled, true) == null, "someone who never had one");
        Check(will(HalfWay, false) == null, "wild, or without Ideology: no number");
    }

    private static void CheckCaptiveFields()
    {
        var supported = (string[])mod.GetType("RiMCP.Shared.ReadShape", true).GetField("PawnFields", Static).GetValue(null);
        Check(supported.Contains("prisoner") && supported.Contains("slave"), "a captive's parts of the row can be asked for");
        Check(supported.Contains("joins"), "and so can joins");
    }
}
