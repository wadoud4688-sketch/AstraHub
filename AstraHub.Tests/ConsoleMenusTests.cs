using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace AstraHub.Tests;

/// <summary>Fonds animés des menus de console : chaque scène citée par le code est livrée, avec sa source et sa version compilée.</summary>
public class ConsoleMenusTests
{
    private static string App([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "AstraHub");

    [Fact]
    public void Chaque_menu_de_console_a_son_fond_compile()
    {
        string scenes = Path.Combine(App(), "Assets", "scenes"), code = File.ReadAllText(Path.Combine(App(), "Views", "ConsoleMenus.cs"));
        var used = Regex.Matches(code, "new\\(\"\\w+\", \"(\\w+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(3, used.Count);
        // Les allumages (PS2, PS3), et les passes que les scènes en 3D dessinent avant l'image finale.
        used.AddRange(Regex.Matches(code, "Boot: \"(\\w+)\"").Select(m => m.Groups[1].Value));
        Assert.Equal(5, used.Count);
        foreach (string stage in Directory.GetFiles(Path.Combine(App(), "Core"), "*Stage.cs"))
            used.AddRange(Regex.Matches(File.ReadAllText(stage), "Shaders\\(\"([\\w-]+)\", \"([\\w-]+)\"\\)").SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value }));
        Assert.True(used.Count > 20);
        foreach (string scene in used.Append("plein").Distinct())
        {
            Assert.True(File.Exists(Path.Combine(scenes, scene + ".hlsl")), scene);
            Assert.Equal("DXBC"u8.ToArray(), File.ReadAllBytes(Path.Combine(scenes, scene + ".cso")).Take(4));
        }
        Assert.Contains(@"Assets\scenes\*.cso", File.ReadAllText(Path.Combine(App(), "AstraHub.csproj")));
    }
}
