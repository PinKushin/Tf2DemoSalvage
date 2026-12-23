using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>One of TF2's shipped weapon scripts, decrypted and ready to be asked for a key.</summary>
/// <remarks>
/// **The reading half of `ReadEncryptedKVFile`** (`weapon_parse.cpp:196-268`), whose order is the whole of it:
///
/// <code>
/// Q_snprintf( szFullName, sizeof( szFullName ), "%s.txt", szFilenameWithoutExtension );
/// if ( bForceReadEncryptedFile || !pKV-&gt;LoadFromFile( pFilesystem, szFullName, pSearchPath ) )
/// {
///     if ( pICEKey )
///     {
///         Q_snprintf( szFullName, sizeof( szFullName ), "%s.ctx", szFilenameWithoutExtension );
///         ...
/// </code>
///
/// **The plain `.txt` first is not a fallback the other way round.** A loose `.txt` is how a mod overrides a weapon,
/// and the game ships only `.ctx` — which is why a `ls` of `tf/scripts/` finds no weapon at all.
///
/// **Extracted because a second caller appeared** (B415). <see cref="WeaponRoles"/> has read these since B283 for
/// `WeaponType`, and the explosion effects need `ExplosionEffect`, `ExplosionPlayerEffect` and
/// `ExplosionWaterEffect` out of the same files — a second copy of the extension order and the cipher key is a
/// second place for them to drift.
/// </remarks>
public sealed class WeaponScript
{
    /// <summary>Valve's own key, <c>GetTFEncryptionKey</c>, <c>tf_shareddefs.cpp:1616</c>.</summary>
    private static readonly byte[] EncryptionKey = "E2NcUkG2"u8.ToArray();

    /// <summary>The script's text, decrypted if it needed to be.</summary>
    private readonly byte[] _text;

    private WeaponScript(string name, byte[] text)
    {
        Name = name;
        _text = text;
    }

    /// <summary>The script's own name, without the folder or the extension.</summary>
    public string Name { get; }

    /// <summary>The whole script, for a probe or a dump. Decrypted.</summary>
    public ReadOnlyMemory<byte> Text => _text;

    /// <summary>
    /// The bare names `scripts/weapon_manifest.txt` lists — what `PrecacheFileWeaponInfoDatabase` (weapon_parse.cpp:163-194)
    /// reads before play, called from `C_World::Precache` → `W_Precache` (c_world.cpp:149, 173). Empty without a manifest.
    /// </summary>
    /// <param name="readFile">Opens a path out of the game's content, or answers null.</param>
    /// <returns>Each `file` entry's `Q_FileBase`, in the manifest's order.</returns>
    public static IReadOnlyList<string> Manifest(Func<string, byte[]?> readFile)
    {
        ArgumentNullException.ThrowIfNull(readFile);

        const string path = "scripts/weapon_manifest.txt";

        if (readFile(path) is not { } bytes)
        {
            return [];
        }

        List<string> names = [];

        foreach (KeyValuesTree entry in KeyValuesTree.Load(bytes, path, _ => null).Children)
        {
            if (string.Equals(entry.Name, "file", StringComparison.OrdinalIgnoreCase) && entry.Value is { Length: > 0 } file)
            {
                names.Add(System.IO.Path.GetFileNameWithoutExtension(file));
            }
        }

        return names;
    }

    /// <summary>Reads one weapon script by name.</summary>
    /// <param name="readFile">Opens a path out of the game's content, or answers null.</param>
    /// <param name="name">
    /// The script's bare name — either an entity name such as <c>tf_weapon_bat</c> or the alias
    /// <see cref="TfWeaponAliases"/> answers, which is the same file under a different case.
    /// </param>
    /// <returns>The script, or <c>null</c> when neither form exists.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static WeaponScript? Read(Func<string, byte[]?> readFile, string name)
    {
        ArgumentNullException.ThrowIfNull(readFile);
        ArgumentNullException.ThrowIfNull(name);

        string path = "scripts/" + name;

        if (readFile(path + ".txt") is { Length: > 0 } plain)
        {
            return new WeaponScript(name, plain);
        }

        return readFile(path + ".ctx") is { Length: > 0 } encrypted
            ? new WeaponScript(name, new IceCipher(EncryptionKey).DecryptAll(encrypted))
            : null;
    }

    /// <summary>One key of the script's top block, as `pKeyValuesData->GetString( key )` reads it.</summary>
    /// <param name="key">The key; matched case-insensitively as Valve's reader does.</param>
    /// <returns>The value, or <c>null</c> when the block does not declare it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <remarks>
    /// **Parsed as KeyValues, not scanned for a quoted pair.** The shipped scripts write some keys bare —
    /// `clip_size 4` in `tf_weapon_rocketlauncher` — which a quoted-pair scan never finds; and a key only in a nested
    /// block (`SoundData`, `TextureData`) is not the top block's, which a scan would have answered with.
    /// </remarks>
    public string? Value(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        _tree ??= KeyValuesTree.Load(_text, Name, _ => null);

        return _tree.Find(key) is { Children.Count: 0 } found ? found.Value : null;
    }

    /// <summary>`GetWpnData().aShootSounds[ … ]`: the script's `SoundData` for a slot (`weapon_parse.cpp`).</summary>
    /// <param name="slot">The slot's name, such as `taunt`.</param>
    /// <returns>The sound script's name, or null for none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="slot"/> is null.</exception>
    public string? Sound(string slot)
    {
        ArgumentNullException.ThrowIfNull(slot);

        _tree ??= KeyValuesTree.Load(_text, Name, _ => null);

        return _tree.Find("SoundData")?.Find(slot) is { Children.Count: 0, Value.Length: > 0 } found ? found.Value : null;
    }

    /// <summary>The parsed script, on first use.</summary>
    private KeyValuesTree? _tree;
}
