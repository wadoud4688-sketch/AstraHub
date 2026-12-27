namespace AstraHub.Services;

/// <summary>
/// Succès Steam que l'histoire principale fait forcément passer, dans l'ordre, relevés jeu par jeu dans la liste publique de Steam.
/// Chaque liste a été contrôlée : de moins en moins de joueurs ont l'étape à mesure qu'elle est loin dans l'histoire.
/// « a|b » : l'une ou l'autre. Le dernier succès ne se gagne qu'à la fin.
/// </summary>
internal static class StoryLists
{
    private const string Metro = "exodus lower_the_b spoiled_dinner new_order sword_of_damocles all_good|all_bad";

    internal static readonly Dictionary<string, string> Steps = new()
    {
        ["292030"] = "LILAC FAMILY_COUNSELOR FRIEND_IN_NEED NECROMANCER SOMETHING_MORE XENONAUT THE_KING PASSED_THE_TRIAL",   // The Witcher 3
        ["3764200"] = "1 2 3 4 5 6 7 8 9 10",   // Resident Evil Requiem
        ["412020"] = Metro, ["1449560"] = Metro,   // Metro Exodus et son édition améliorée
        ["214490"] = "CA_PROGRESSION_01 CA_PROGRESSION_02 CA_PROGRESSION_03 CA_PROGRESSION_04 CA_PROGRESSION_05 CA_PROGRESSION_06 CA_PROGRESSION_07 CA_PROGRESSION_09 CA_PROGRESSION_10 CA_PROGRESSION_11 CA_PROGRESSION_12 CA_PROGRESSION_13 CA_PROGRESSION_14 CA_PROGRESSION_15 CA_PROGRESSION_16 CA_PROGRESSION_17",   // Alien: Isolation
        ["3035570"] = "ACMirage_Ach_1 ACMirage_Ach_2 ACMirage_Ach_3 ACMirage_Ach_4 ACMirage_Ach_5 ACMirage_Ach_6 ACMirage_Ach_7 ACMirage_Ach_8",   // Assassin's Creed Mirage
        ["812140"] = "001 002 003 004 005 006 007 008 009 010",   // Assassin's Creed Odyssey
        ["582160"] = "001 002 004 005 007 006 008 010 011",   // Assassin's Creed Origins
        ["3159330"] = "ACShadows_Ach_1 ACShadows_Ach_2 ACShadows_Ach_3 ACShadows_Ach_4 ACShadows_Ach_5",   // Assassin's Creed Shadows
        ["1086940"] = "BG3_Quest01 BG3_Quest02 BG3_Quest03 BG3_Quest04|BG3_Quest05",   // Baldur's Gate 3
        ["409720"] = "ACHIEVEMENT_141 ACHIEVEMENT_142 ACHIEVEMENT_143 ACHIEVEMENT_144 ACHIEVEMENT_145 ACHIEVEMENT_146 ACHIEVEMENT_147 ACHIEVEMENT_148 ACHIEVEMENT_149 ACHIEVEMENT_150",   // BioShock 2
        ["8870"] = "Achievement_1 Achievement_2 Achievement_3 Achievement_4 Achievement_5 Achievement_6 Achievement_7 Achievement_8 Achievement_10",   // BioShock Infinite
        ["409710"] = "ACHIEVEMENT_20 ACHIEVEMENT_22 ACHIEVEMENT_24 ACHIEVEMENT_26 ACHIEVEMENT_28 ACHIEVEMENT_30 ACHIEVEMENT_135 ACHIEVEMENT_55",   // BioShock Remastered
        ["1285190"] = "Achievement_25 Achievement_27 Achievement_26 Achievement_28 Achievement_29",   // Borderlands 4
        ["1903340"] = "SPRING_MEADOWS FLYING_WATERS ANCIENT_SANCTUARY GESTRAL_VILLAGE ESQUIES_NEST STONE_WAVE_CLIFFS FORGOTTEN_BATTLEFIELD GRANDIS_STATION OLD_LUMIERE FIRST_AXON SECOND_AXON MONOLITH PAINTRESS BACK_TO_LUMIERE THE_END",   // Clair Obscur: Expedition 33
        ["3577020"] = "ACH_NewHome ACH_MarikoRoom ACH_MusicWeShared ACH_MartinRoom ACH_Passion ACH_MrsGreensRoom ACH_FioreRoom ACH_KathyMarcusRoom ACH_NoahRoom ACH_MarikoMartinRoom ACH_FinishGame",   // Clean Start
        ["870780"] = "ITS_A_SHIFTING_PLACE_ACHIEVEMENT HOTLINE_RING_ACHIEVEMENT LOCK_DOWN_WITH_YOUR_SOCKS_ON_ACHIEVEMENT MARSHALL_MARSHALL_MARSHALL_ACHIEVEMENT ROCK_OUT_ACHIEVEMENT BROTHERS_KEEPER_ACHIEVEMENT ORDINARY_WORLD_ACHIEVEMENT THE_FISHER_KING_ACHIEVEMENT LARGE_HEDRON_COLLIDER_ACHIEVEMENT WAKE_ACHIEVEMENT",   // Control
        ["335300"] = "ACHIEVEMENT_05 ACHIEVEMENT_06 ACHIEVEMENT_09 ACHIEVEMENT_07 ACHIEVEMENT_08 ACHIEVEMENT_10 ACHIEVEMENT_02 ACHIEVEMENT_03 ACHIEVEMENT_04",   // Dark Souls II
        ["374320"] = "ACH27 ACH28 ACH30 ACH04 ACH31 ACH32 ACH33 ACH34 ACH05 ACH06 ACH35 ACH07 ACH01|ACH02|ACH03",   // Dark Souls III
        ["570940"] = "ACHIEVEMENT_FRPG_ACHIEVEMENTS_29 ACHIEVEMENT_FRPG_ACHIEVEMENTS_30 ACHIEVEMENT_FRPG_ACHIEVEMENTS_34 ACHIEVEMENT_FRPG_ACHIEVEMENTS_38 ACHIEVEMENT_FRPG_ACHIEVEMENTS_37 ACHIEVEMENT_FRPG_ACHIEVEMENTS_35 ACHIEVEMENT_FRPG_ACHIEVEMENTS_36 ACHIEVEMENT_FRPG_ACHIEVEMENTS_01|ACHIEVEMENT_FRPG_ACHIEVEMENTS_02",   // Dark Souls Remastered
        ["1259420"] = "DG1_ACH_0 DG1_ACH_2 DG1_ACH_1 DG1_ACH_3 DG1_ACH_4 DG1_ACH_5 DG1_ACH_6 DG1_ACH_7 DG1_ACH_8 DG1_ACH_9 DG1_ACH_10",   // Days Gone
        ["601150"] = "Achievements_06 Achievements_09 Achievements_12 Achievements_14 Achievements_16 Achievements_18 Achievements_20 Achievements_23 Achievements_24 Achievements_00|Achievements_01|Achievements_02|Achievements_03|Achievements_04",   // Devil May Cry 5
        ["379720"] = "ach_4 ach_5 ach_1 ach_2 ach_3",   // Doom
        ["782330"] = "NEW_ACHIEVEMENT_1_0 NEW_ACHIEVEMENT_1_1 NEW_ACHIEVEMENT_1_2 NEW_ACHIEVEMENT_1_4 NEW_ACHIEVEMENT_1_5 NEW_ACHIEVEMENT_1_6",   // Doom Eternal
        ["3017860"] = "NEW_ACHIEVEMENT_1_0 NEW_ACHIEVEMENT_1_1 NEW_ACHIEVEMENT_1_2 NEW_ACHIEVEMENT_1_3 NEW_ACHIEVEMENT_1_4 NEW_ACHIEVEMENT_1_5 NEW_ACHIEVEMENT_1_6 NEW_ACHIEVEMENT_1_7",   // Doom: The Dark Ages
        ["239140"] = "ACH_1 ACH_2 ACH_3 ACH_4 ACH_5 ACH_6 ACH_8 ACH_7 ACH_9",   // Dying Light
        ["534380"] = "ACH_1 ACH_3 ACH_5 ACH_7 ACH_9 ACH_10 ACH_8 ACH_11 ACH_13 ACH_14",   // Dying Light 2
        ["1245620"] = "ACH39 ACH04|ACH18|ACH05|ACH07|ACH09 ACH29 ACH06 ACH21 ACH41 ACH20 ACH10 ACH11 ACH01|ACH02|ACH03",   // Elden Ring
        ["377160"] = "NEW_ACHIEVEMENT_1_0 NEW_ACHIEVEMENT_2_0 NEW_ACHIEVEMENT_3_0 NEW_ACHIEVEMENT_4_0 NEW_ACHIEVEMENT_5_0 NEW_ACHIEVEMENT_6_0 NEW_ACHIEVEMENT_7_0 NEW_ACHIEVEMENT_9_0 NEW_ACHIEVEMENT_8_0|NEW_ACHIEVEMENT_12_0",   // Fallout 4
        ["22380"] = "A31 A32 A33 A34|A35|A36|A37 A40|A38|A39|A41",   // Fallout: New Vegas
        ["383870"] = "VG_DAY1 VG_DAY2 VG_DAY76 VG_DAY77 VG_DAY79",   // Firewatch
        ["2215430"] = "_autoGenTrophy_0001 _autoGenTrophy_0002 _autoGenTrophy_0003 _autoGenTrophy_0005 _autoGenTrophy_0007 _autoGenTrophy_0008 _autoGenTrophy_0009 _autoGenTrophy_0010 _autoGenTrophy_0011 _autoGenTrophy_0012",   // Ghost of Tsushima
        ["1593500"] = "ACHIEVEMENT_1 ACHIEVEMENT_2 ACHIEVEMENT_3 ACHIEVEMENT_4 ACHIEVEMENT_5 ACHIEVEMENT_6 ACHIEVEMENT_7 ACHIEVEMENT_9 ACHIEVEMENT_10 ACHIEVEMENT_11",   // God of War
        ["2322010"] = "NEW_ACHIEVEMENT_1_9 NEW_ACHIEVEMENT_1_10 NEW_ACHIEVEMENT_1_12 NEW_ACHIEVEMENT_1_14 NEW_ACHIEVEMENT_1_15 NEW_ACHIEVEMENT_1_25 NEW_ACHIEVEMENT_1_16 NEW_ACHIEVEMENT_2_1",   // God of War Ragnarök
        ["12210"] = "THETOUR KEYMISSION0 KEYMISSION1 KEYMISSION2 KEYMISSION4 STORYDONE",   // Grand Theft Auto IV
        ["271590"] = "ACH00 ACH05 ACH01 ACH06 ACH42 ACH07 ACH08 ACH03 ACH09 ACH04",   // Grand Theft Auto V
        ["3240220"] = "ACH00 ACH05 ACH01 ACH06 ACH42 ACH07 ACH08 ACH03 ACH09 ACH04",   // Grand Theft Auto V
        ["220"] = "HL2_ESCAPE_APARTMENTRAID HL2_GET_CROWBAR HL2_GET_AIRBOAT HL2_GET_AIRBOATGUN HL2_GET_GRAVITYGUN HL2_BEAT_CEMETERY HL2_KILL_ODESSAGUNSHIP HL2_BEAT_TURRETSTANDOFF2 HL2_FOLLOWFREEMAN HL2_BEAT_PLAZASTANDOFF HL2_BEAT_SUPRESSIONDEVICE HL2_BEAT_GAME",   // Half-Life 2
        ["546560"] = "TRACK_A1_INTRO_WORLD_2 TRACK_A2_QUARANTINE_ENTRANCE TRACK_A2_TRAIN_YARD TRACK_A3_STATION_STREET TRACK_A3_HOTEL_LOBBY_BASEMENT TRACK_A3_HOTEL_STREET TRACK_A3_C17_PROCESSING_PLANT TRACK_A4_C17_ZOO TRACK_A4_C17_TANKER_YARD TRACK_A5_VAULT TRACK_A5_ENDING",   // Half-Life: Alyx
        ["990080"] = "PFA_6 PFA_7 PFA_8 PFA_12 PFA_10 PFA_13",   // Hogwarts Legacy
        ["2420110"] = "Trophy004 Trophy005 Trophy006 Trophy007 Trophy011 Trophy008 Trophy009 Trophy010 Trophy012 Trophy013 Trophy014",   // Horizon Forbidden West
        ["1151640"] = "NEW_ACHIEVEMENT_4_9 NEW_ACHIEVEMENT_4_10 NEW_ACHIEVEMENT_4_11 NEW_ACHIEVEMENT_4_12 NEW_ACHIEVEMENT_4_13 NEW_ACHIEVEMENT_4_14 NEW_ACHIEVEMENT_4_15 NEW_ACHIEVEMENT_4_16 NEW_ACHIEVEMENT_4_17 NEW_ACHIEVEMENT_4_19",   // Horizon Zero Dawn
        ["2561580"] = "followedrost_steachings defeatedthesawtooth triumphedintheproving foughtbackthecorruption learnedoftheancientpast crashedtheeclipsenetwork discoveredthetruth brokethesiegeofallmother recoveredapowerfulweapon endedthewarmachinethreat",   // Horizon Zero Dawn
        ["1172380"] = "Achievement_GOSCC_7 Achievement_GOSCC_8 Achievement_GOSCC_9 Achievement_GOSCC_10 Achievement_GOSCC_15 Achievement_GOSCC_16 Achievement_GOSCC_17 Achievement_GOSCC_11 Achievement_GOSCC_6",   // Jedi: Fallen Order
        ["1774580"] = "Achievement_GOSCC_a2 Achievement_GOSCC_a3 Achievement_GOSCC_a4 Achievement_GOSCC_a5 Achievement_GOSCC_a7 Achievement_GOSCC_a8 Achievement_GOSCC_a9 Achievement_GOSCC_a10 Achievement_GOSCC_a11 Achievement_GOSCC_a12 Achievement_GOSCC_a13",   // Jedi: Survivor
        ["225540"] = "ach_back_in_the_saddle ach_getting_out_alive ach_you_want_a_war ach_the_true_power_of_bavarium ach_finally_on_the_offensive ach_freedom_reigns ach_knowing_the_cost_of_war ach_mm400",   // Just Cause 3
        ["1954200"] = "ACH_RELIC_KNIFE ACH_RELIC_FOOD_OFFERING ACH_RELIC_LANTERN ACH_RELIC_OX ACH_RELIC_HAMMER ACH_RELIC_VILLAGE_HEART ACH_RELIC_INCENSE ACH_RELIC_VILLAGE_CREST ACH_RELIC_HARPOON ACH_BOSS_ROT_GOD",   // Kena: Bridge of Spirits
        ["1627720"] = "LOP_124 LOP_125 LOP_126 LOP_127 LOP_128 LOP_129 LOP_130 LOP_131 LOP_132 LOP_133 LOP_134 LOP_135 LOP_104|LOP_103|LOP_102",   // Lies of P
        ["1030840"] = "ACHIEVEMENT_0 ACHIEVEMENT_1 ACHIEVEMENT_2 ACHIEVEMENT_3 ACHIEVEMENT_4 ACHIEVEMENT_5 ACHIEVEMENT_6 ACHIEVEMENT_7 ACHIEVEMENT_8 ACHIEVEMENT_9 ACHIEVEMENT_10 ACHIEVEMENT_11 ACHIEVEMENT_12 ACHIEVEMENT_13 ACHIEVEMENT_14 ACHIEVEMENT_15 ACHIEVEMENT_16 ACHIEVEMENT_17 ACHIEVEMENT_18 ACHIEVEMENT_19",   // Mafia: Definitive Edition
        ["1817070"] = "knockingdownkingpin shockandawe demonsemerge thesixassemble grounded stingandsmash endgame",   // Marvel's Spider-Man
        ["2651280"] = "DefeatSandman CompleteAct1 DefeatLizard DefeatLi DefeatKraven VenomModeKills ReverseFluxTargetCount VenoMJ AntiVenomSymbioteKill",   // Marvel's Spider-Man 2
        ["43160"] = "within_a_hair_of_death big_momma secret cest_la_vie|redemption",   // Metro: Last Light
        ["1687950"] = "TrophyTitle_01_fiber_Steam TrophyTitle_02_fiber_Steam TrophyTitle_03_fiber_Steam TrophyTitle_04_fiber_Steam TrophyTitle_05_fiber_Steam TrophyTitle_06_fiber_Steam TrophyTitle_07_fiber_Steam TrophyTitle_09_fiber_Steam",   // Persona 5 Royal
        ["4115450"] = "ACH_001 ACH_002 ACH_003 ACH_004 ACH_005 ACH_006 ACH_008 ACH_007 ACH_009 ACH_010 ACH_011 ACH_012 ACH_013|ACH_027",   // Phantom Blade Zero
        ["620"] = "ACH.SURVIVE_CONTAINER_RIDE ACH.WAKE_UP ACH.LASER ACH.BRIDGE ACH.BREAK_OUT ACH.STALEMATE_ASSOCIATE ACH.BLUE_GEL ACH.ORANGE_GEL ACH.WHITE_GEL ACH.TRACTOR_BEAM ACH.WHEATLEY_TRIES_TO ACH.SHOOT_THE_MOON",   // Portal 2
        ["1174180"] = "Achievement1 Achievement3 Achievement4 Achievement5 Achievement6 Achievement7 Achievement8 Achievement10",   // Red Dead Redemption 2
        ["952060"] = "NEW_ACHIEVEMENT_1_1 NEW_ACHIEVEMENT_1_2 NEW_ACHIEVEMENT_1_3 NEW_ACHIEVEMENT_1_12 NEW_ACHIEVEMENT_1_4 NEW_ACHIEVEMENT_1_13 NEW_ACHIEVEMENT_1_15 NEW_ACHIEVEMENT_1_16 NEW_ACHIEVEMENT_1_18 NEW_ACHIEVEMENT_1_19",   // Resident Evil 3
        ["2050650"] = "7 8 10 11 12",   // Resident Evil 4
        ["1196590"] = "1 3 4 5 6 8 9 10|11|12|13",   // Resident Evil Village
        ["391220"] = "NEW_ACHIEVEMENT_17_5 NEW_ACHIEVEMENT_17_6 NEW_ACHIEVEMENT_17_7 NEW_ACHIEVEMENT_17_8 NEW_ACHIEVEMENT_17_9 NEW_ACHIEVEMENT_17_10 NEW_ACHIEVEMENT_17_11 NEW_ACHIEVEMENT_17_12",   // Rise of the Tomb Raider
        ["814380"] = "ACH20 ACH22 ACH25 ACH23 ACH26 ACH28 ACH29 ACH09|ACH10|ACH11|ACH12",   // Sekiro
        ["750920"] = "PathOfTheStars CrimsonBlade RecipeForDisaster SurvivalInstincts FireOflife TheHiddenCity TheUnderworld FamilyTies HeartOfTheSerpent TheChosenOne BackToPaititi QueenOfTheDamned",   // Shadow of the Tomb Raider
        ["1817190"] = "rhinorodeo theharlemexpress hangingbyathread thecoreoftheproblem truedeception explodingbulldozer familydrama ultimatesacrifice",   // Spider-Man: Miles Morales
        ["1716740"] = "2 3 4 5 6 7 8 9 10",   // Starfield
        ["1332010"] = "ACH_012 ACH_013 ACH_014 ACH_015 ACH_016",   // Stray
        ["72850"] = "NEW_ACHIEVEMENT_1_0 NEW_ACHIEVEMENT_2_0 NEW_ACHIEVEMENT_3_0 NEW_ACHIEVEMENT_4_0 NEW_ACHIEVEMENT_5_0 NEW_ACHIEVEMENT_6_0 NEW_ACHIEVEMENT_7_0 NEW_ACHIEVEMENT_8_0",   // The Elder Scrolls V: Skyrim
        ["489830"] = "NEW_ACHIEVEMENT_1_0 NEW_ACHIEVEMENT_2_0 NEW_ACHIEVEMENT_3_0 NEW_ACHIEVEMENT_4_0 NEW_ACHIEVEMENT_5_0 NEW_ACHIEVEMENT_6_0 NEW_ACHIEVEMENT_7_0 NEW_ACHIEVEMENT_8_0",   // The Elder Scrolls V: Skyrim
        ["612880"] = "ach_2 ach_3 ach_4 ach_5 ach_6 ach_7 ach_8 ach_9 ach_10",   // Wolfenstein II
    };

    /// <summary>Nom de chaque étape, quand les succès sont ceux de chapitres numérotés : affiché pour le chapitre en cours.</summary>
    internal static readonly Dictionary<string, string[]> Names = new()
    {
        ["1174180"] = ["Chapitre 1", "Chapitre 2", "Chapitre 3", "Chapitre 4", "Chapitre 5", "Chapitre 6", "Chapitre 6", "Épilogue"],   // Red Dead Redemption 2
        ["812140"] = ["Prologue", "Épisode 1", "Épisode 2", "Épisode 3", "Épisode 4", "Épisode 5", "Épisode 6", "Épisode 7", "Épisode 8", "Épisode 9"],   // Assassin's Creed Odyssey
    };

    /// <summary>Minutes de chaque étape, relevées sur une partie complète filmée, pour les jeux dont les étapes sont très inégales.</summary>
    internal static readonly Dictionary<string, double[]> Lengths = new() { ["292030"] = [185, 521, 479, 249, 179, 192, 135, 26] };

    /// <summary>Jeux dont les chapitres numérotés couvrent toute l'histoire : tous faits, elle est terminée. Pour les autres, rien ne le garantit.</summary>
    internal static readonly HashSet<string> Whole = ["752590", "1182900", "1462040", "2909400", "1693980"];   // les deux A Plague Tale, Final Fantasy VII Remake et Rebirth, Dead Space
}
