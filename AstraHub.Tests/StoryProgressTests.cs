using AstraHub.Services;
using Xunit;

namespace AstraHub.Tests;

public class StoryProgressTests
{
    // ───────────── Cyberpunk 2077 ─────────────
    private static string Metadata(string finished, string play = "partie-1", string at = "18:49:15, 24.12.2026", string tracked = "", bool end = false, bool extension = false) =>
        "{\"Data\":{\"metadata\":" + System.Text.Json.JsonSerializer.Serialize(new { finishedQuests = finished, playthroughID = play, timestampString = at, trackedQuestEntry = tracked, isEndGameSave = end, additionalContentIds = extension ? new[] { "EP1" } : [] }) + "}}";

    private static Story? Cyber(params string[] files) => StoryRules.Cyber(files.Select(f => StoryRules.ReadCyber(f, DateTime.MinValue)).OfType<CyberSave>().ToList());

    [Fact]
    public void Seules_les_missions_principales_finies_comptent()
    {
        var story = Cyber(Metadata("q004 q005 q000 q001 q003 q101 ma_wat_lch_14 ma_wat_lch_04", tracked: "quests/main_quest/act_01/q105_dollhouse/dollhouse/into_dollhouse"));
        Assert.True(story is { Done: 6, Total: 14, Now: "Automatic Love", FromSaves: true, Finished: false });
        Assert.Equal("36 %", story!.Text);
        Assert.Equal("6 étapes sur 14, selon leur durée", story.Detail.Replace(' ', ' '));
    }

    [Fact]
    public void Phantom_Liberty_compte_seulement_si_elle_est_installee()
    {
        string all = "q000 q001 q003 q004 q005 q101";
        Assert.Equal("23 %", Cyber(Metadata(all, extension: true))!.Text);
        Assert.Equal(19, Cyber(Metadata(all, extension: true))!.Total);
        Assert.True(Cyber(Metadata(all, end: true, extension: true))!.Finished);
    }

    [Fact]
    public void Une_mission_secondaire_suivie_ne_donne_pas_de_titre() =>
        Assert.Equal("", Cyber(Metadata("q000", tracked: "quests/side_quest/sq_q001_wakako/wakako/00_reward"))!.Now);

    [Fact]
    public void Un_seul_chemin_du_grand_final_compte()
    {
        string all = "q000 q001 q003 q004 q005 q101 q103 q104 q105 q108 q110 q112";
        Assert.Equal(12, Cyber(Metadata(all))!.Done);
        Assert.Equal(13, Cyber(Metadata(all + " q114"))!.Done);
        Assert.Equal(13, Cyber(Metadata(all + " q113 q115 q116"))!.Done);
        Assert.True(Cyber(Metadata(all + " q114 q116 q202"))!.Finished);
        Assert.Equal("Histoire terminée", Cyber(Metadata(all + " q306 q307"))!.Text);
    }

    [Fact]
    public void Apres_la_fin_le_retour_avant_le_point_de_non_retour_reste_fini()
    {
        string all = "q000 q001 q003 q004 q005 q101 q103 q104 q105 q108 q110 q112";
        Assert.True(Cyber(Metadata(all, at: "10:00:00, 2.1.2027"), Metadata(all + " q114 q116 q202", at: "9:00:00, 1.1.2027"))!.Finished);
        Assert.True(Cyber(Metadata(all, end: true))!.Finished);
    }

    [Fact]
    public void La_partie_sauvegardee_en_dernier_est_choisie_par_l_heure_du_jeu()
    {
        var story = Cyber(Metadata("q000 q001 q003 q004 q005 q101", "ancienne", "23:59:59, 30.11.2026"), Metadata("q000", "nouvelle", "0:05:00, 1.12.2026"));
        Assert.Equal(1, story!.Done);
    }

    [Fact]
    public void Sauvegarde_illisible_ou_absente_pas_de_barre()
    {
        Assert.Null(Cyber());
        foreach (string bad in new[] { "", "{", "[]", "{}", """{"Data":3}""", """{"Data":{"metadata":{}}}""", """{"Data":{"metadata":{"playthroughID":5}}}""" })
            Assert.Null(StoryRules.ReadCyber(bad, DateTime.Now));
        Assert.Empty(StoryRules.ReadCyber("""{"Data":{"metadata":{"playthroughID":"a","finishedQuests":null}}}""", DateTime.Now)!.Finished);
    }

    // ───────────── Succès Steam ─────────────
    private static Story? Steam(string app, params (string Id, string Text, bool Won)[] list) => StoryRules.Achievements(app, list.Select(a => new StoryStep(a.Id, a.Text, a.Won)).ToList());
    private static (string, string, bool)[] Texts(params string[] texts) => texts.Select((t, i) => ("s" + i, t.TrimEnd('*'), t.EndsWith('*'))).ToArray();

    private static readonly string[] Witcher = ["LILAC", "FAMILY_COUNSELOR", "FRIEND_IN_NEED", "NECROMANCER", "SOMETHING_MORE", "XENONAUT", "THE_KING", "PASSED_THE_TRIAL"];

    [Fact]
    public void Liste_verifiee_a_la_main()
    {
        var story = Steam("292030", Witcher.Append("GWENT_MASTER").Select((id, i) => (id, "", i is < 4 or 8)).ToArray());
        Assert.True(story is { Done: 4, Total: 8, Finished: false });
        Assert.Equal(73, story!.Percent);   // Skellige finie : près des trois quarts du temps, pas la moitié
        // Le dernier succès ne se gagne qu'à la fin : une étape passée sans succès ne bloque pas la barre.
        Assert.True(Steam("292030", Witcher.Select(id => (id, "", id is "LILAC" or "PASSED_THE_TRIAL")).ToArray())!.Finished);
        // Une étape a disparu de la liste du jeu : plus rien d'affiché.
        Assert.Null(Steam("292030", Witcher.Skip(1).Select(id => (id, "", true)).ToArray()));
    }

    [Fact]
    public void Deux_fins_possibles_une_seule_suffit()
    {
        string[] steps = ["exodus", "lower_the_b", "spoiled_dinner", "new_order", "sword_of_damocles", "all_good", "all_bad"];
        Assert.Equal(new Story(1, 6), Steam("1449560", steps.Select(id => (id, "", id == "exodus")).ToArray()));
        Assert.True(Steam("412020", steps.Select(id => (id, "", id == "all_bad")).ToArray())!.Finished);
    }

    [Fact]
    public void Chapitres_numerotes_qui_se_suivent()
    {
        Assert.Equal(new Story(2, 3, "acte", "Acte 3", Whole: false), Steam("1", Texts("Complete Act 1.*", "Complete Act 2.*", "Complete Act 3.", "Defeat 100 different Bosses.*")));
        Assert.Equal(("100 %", ""), Label(Steam("1", Texts("Complete Chapter 1*", "Complete Chapter 2*", "Complete Chapter 3*", "Complete Chapter 4*", "Complete Chapter 5*"))!));
        Assert.Equal(("33 %", "Épisode 2 : Out of Time"), Label(Steam("1", Texts("Finish Episode 1: Chrysalis*", "Finish Episode 2: Out of Time", "Finish Episode 3: Chaos Theory", "Take optional photo #1 in Episode 1: Chrysalis*"))!));
        Assert.Equal(new Story(1, 4, "chapitre", "Chapitre 2", Whole: false), Steam("1", Texts("Complete Chapter I*", "Complete Chapter II", "Complete Chapter III", "Complete Chapter IV")));
        Assert.Equal(new Story(2, 4, "épisode", "Saison 2, épisode 1", Whole: false), Steam("1", Texts("Completed Season 1 Episode 1*", "Completed Season 1 Episode 2*", "Completed Season 2 Episode 1", "Completed Season 2 Episode 2", "Completed Michonne Episode 1*")));
    }

    [Theory]
    [InlineData("Complete Chapter 1*|Complete Chapter 2")]                                                              // trop court
    [InlineData("Complete Chapter 1*|Complete Chapter 2|Complete Chapter 4")]                                           // un trou
    [InlineData("Complete Chapter 2*|Complete Chapter 3|Complete Chapter 4")]                                           // ne commence pas à 1
    [InlineData("Complete Chapter 1*|Complete Chapter 1|Complete Chapter 2|Complete Chapter 3")]                        // deux fois le même
    [InlineData("Complete Act 1*|Complete Act 2|Complete Act 3|Complete Chapter 1")]                                    // actes et chapitres mêlés
    [InlineData("Complete Chapter 1 on Hard*|Complete Chapter 2 on Hard|Complete Chapter 3 on Hard")]                   // une condition en plus
    [InlineData("Complete Chapter 1 without dying*|Complete Chapter 2 without dying|Complete Chapter 3 without dying")]
    [InlineData("Reach level 10*|Reach level 20*|Reach level 30|Reach level 40")]                                       // niveaux du joueur
    [InlineData("Complete Level 1*|Complete Level 2*|Complete Level 3")]
    [InlineData("Completed Season 1 Episode 1*|Completed Season 1 Episode 2|Completed Season 3 Episode 1")]             // une saison manque
    [InlineData("Finish the game*|Finish the game on Hard|Play for 10 hours*")]
    public void Dans_le_doute_pas_de_barre(string texts) => Assert.Null(Steam("1", Texts(texts.Split('|'))));

    [Fact]
    public void Aucun_succes_aucune_barre() => Assert.Null(Steam("1"));

    private static (string, string) Label(Story story) => (story.Text, story.Now);

    [Fact]
    public void Un_titre_cache_par_Steam_reste_cache() =>
        Assert.Equal("Épisode 1", StoryRules.Achievements("1", [new("a", "Finish Episode 1: Secret", false, true), new("b", "Finish Episode 2: Autre", false, true), new("c", "Finish Episode 3", false)])!.Now);

    [Fact]
    public void Pourcentage_jamais_a_cent_avant_la_fin()
    {
        Assert.Equal((99, "99 %"), (new Story(299, 300).Percent, new Story(299, 300).Short));
        Assert.Equal((0, "", "0 %"), (new Story(0, 6).Percent, new Story(0, 6).Short, new Story(0, 6).Text));
        Assert.Equal((100, "Histoire terminée"), (new Story(3, 3).Percent, new Story(3, 3).Text));
    }

    [Fact]
    public void Les_mots_s_accordent()
    {
        Assert.Equal("0 acte sur 6", new Story(0, 6, "acte").Detail);
        Assert.Equal("1 étape sur 14", new Story(1, 14).Detail);
        Assert.Equal(0.5, new Story(7, 14).Share);
    }
}
