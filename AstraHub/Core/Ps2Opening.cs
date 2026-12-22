using System.Buffers.Binary;
using System.Numerics;

namespace AstraHub.Core;

/// <summary>
/// Ce que le démarrage de la PlayStation 2 affiche, lu en mémoire dans le BIOS de l'utilisateur : ses textures, et la place de ses
/// tours dans son programme de menu. Rien n'est fourni avec AstraHub ni écrit sur le disque : sans BIOS, pas de démarrage.
/// </summary>
internal sealed class Ps2Opening
{
    public const int Slots = 21, Towers = 6, Rows = 14, Columns = 9;

    /// <summary>Images carrées, rouge vert bleu alpha.</summary>
    public required byte[] Wall, FogA, FogB, FogC, Mirror, Glow, Relief, Text;
    /// <summary>Case (rangée, colonne) de chaque tour des 21 jeux retenus par la console.</summary>
    public required (int Row, int Column)[] Cells;
    /// <summary>Position de chaque case.</summary>
    public required Vector3[] Grid;

    private static readonly object Gate = new();
    private static (Ps2Bios Bios, Ps2Opening? Opening)? _known;

    /// <summary>Le démarrage du BIOS de l'utilisateur, ou null s'il n'en a pas (ou s'il est rangé autrement). Gardé en mémoire jusqu'à <see cref="Forget"/>.</summary>
    public static Ps2Opening? Load()
    {
        lock (Gate)
        {
            if (ConsoleFiles.Ps2() is not { } bios) return null;
            if (_known?.Bios != bios)
            {
                Ps2Opening? made = null;
                try { made = Read(bios); }
                catch (Exception ex) { Log.Error("Démarrage de la PlayStation 2", ex); }
                _known = (bios, made);
            }
            return _known?.Opening;
        }
    }

    public static void Forget() { lock (Gate) _known = null; }

    private static Ps2Opening? Read(Ps2Bios bios)
    {
        byte[] Item(string name) => bios.Item("TEXIMAGE", name);
        if (Colors(Item("TEXOWAL0"), 256) is not { } wall || Colors(Item("TEXOFOG4"), 64) is not { } a || Colors(Item("TEXOFOG2"), 64) is not { } b
            || Colors(Item("TEXOFOG1"), 64) is not { } c || Colors(Item("TEXOREF"), 128) is not { } mirror) return null;
        byte[] glow = Item("TEXOCRBL"), front = Item("TEXOBLP"), back = Item("TEXOBLPR"), text = Item("TEXOSCE"), program = bios.Program();
        if (glow.Length != 64 * 64 * 4 || front.Length != 64 * 64 || back.Length != 64 * 64 || text.Length != 256 * 64 * 2) return null;

        var relief = new byte[64 * 64 * 4];
        for (int i = 0; i < 64 * 64; i++) (relief[i * 4], relief[i * 4 + 1], relief[i * 4 + 3]) = (front[i], back[i], 255);
        var words = new byte[256 * 256 * 4];   // seul le premier quart sert ; carrée, comme les autres
        for (int i = 0; i < 256 * 64; i++) (words[i * 4], words[i * 4 + 1], words[i * 4 + 2], words[i * 4 + 3]) = (text[i * 2], text[i * 2], text[i * 2], text[i * 2 + 1]);

        // Table des tours : 21 jeux x 6 cases, puis la position des 14 x 9 cases.
        Span<byte> start = stackalloc byte[48];
        int[] first = [0, 0, 0, 1, 0, 2, 0, 3, 1, 0, 1, 1];
        for (int i = 0; i < first.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(start[(i * 4)..], first[i]);
        int table = program.AsSpan().IndexOf(start), grid = table + Slots * Towers * 8 + 32;
        if (table < 0 || grid + Rows * Columns * 16 > program.Length) return null;
        var cells = new (int, int)[Slots * Towers];
        for (int i = 0; i < cells.Length; i++)
        {
            int row = BinaryPrimitives.ReadInt32LittleEndian(program.AsSpan(table + i * 8)), column = BinaryPrimitives.ReadInt32LittleEndian(program.AsSpan(table + i * 8 + 4));
            if (row is < 0 or >= Rows || column is < 0 or >= Columns) return null;
            cells[i] = (row, column);
        }
        var places = new Vector3[Rows * Columns];
        for (int i = 0; i < places.Length; i++)
        {
            float At(int n) => BinaryPrimitives.ReadSingleLittleEndian(program.AsSpan(grid + i * 16 + n * 4));
            var p = new Vector3(At(0), At(1), At(2));
            if (!(p.Length() < 40)) return null;   // aussi si ce n'est pas un nombre
            places[i] = p;
        }
        return new() { Wall = wall, FogA = a, FogB = b, FogC = c, Mirror = mirror, Glow = glow, Relief = relief, Text = words, Cells = cells, Grid = places };
    }

    /// <summary>Image de la console en 16 bits (5 par couleur), après 16 octets : comme elle, on compte sa taille dans l'image (2 pixels).</summary>
    private static byte[]? Colors(byte[] raw, int size)
    {
        if (raw.Length < 16 + size * size * 2 || BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(16)) != size || BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(18)) != size) return null;
        var to = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            int v = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(16 + i * 2));
            (to[i * 4], to[i * 4 + 1], to[i * 4 + 2], to[i * 4 + 3]) = ((byte)((v & 31) << 3), (byte)((v >> 5 & 31) << 3), (byte)((v >> 10 & 31) << 3), 255);
        }
        return to;
    }
}
