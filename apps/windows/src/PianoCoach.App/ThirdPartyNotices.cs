namespace PianoCoach.App;

/// <summary>A component the app uses, for the About / open-source licenses screen.</summary>
/// <param name="Package">The NuGet package id when it comes from a PackageReference, so tests can check the version.</param>
/// <summary>
/// A full piece bundled from fixtures/complex/scores (Team Leader decision for W16), shipped as <paramref name="File"/>
/// in the app's Scores folder, with the attribution the app shows next to it.
/// </summary>
public sealed record BundledScore(string File, string Fixture, string Title, string Work, string License, string LicenseUrl)
{
    public string Attribution => $"{Work} · from PDMX / MuseScore.com · {License}";
}

public sealed record ThirdPartyComponent(string Name, string Version, string License, string Use, string SourceUrl, string? LicenseUrl = null, string? Package = null);

/// <summary>
/// What the app ships or relies on, and under which terms. Plain data without WinUI types, so the tests compile it in
/// and check the versions against the project file and the Verovio build script.
/// </summary>
public static class ThirdPartyNotices
{
    public const string VerovioTag = "version-6.4.1";

    /// <summary>Where this Verovio build's source came from, shown in About.</summary>
    public const string VerovioSourceFile = "verovio-source.txt";

    /// <summary>License texts shipped next to verovio.dll in the app's <c>verovio</c> folder, copied by native\build-verovio.ps1.</summary>
    public static readonly string[] VerovioLicenseFiles = ["verovio-COPYING.LESSER", "verovio-COPYING", VerovioSourceFile];

    /// <summary>
    /// Notices of the third-party code compiled into this Verovio build and of its font data
    /// (apps\windows\native\verovio-third-party-notices.txt), shipped in the <c>verovio</c> folder and shown in About.
    /// </summary>
    public const string VerovioNoticesFile = "verovio-third-party-notices.txt";

    /// <summary>
    /// What build-verovio.ps1 (NO_HUMDRUM_SUPPORT) compiles into verovio.dll or ships in its data folder beyond Verovio's
    /// own code, each with a line its notice must contain.
    /// </summary>
    public static readonly (string Component, string Notice)[] VerovioBundled =
    [
        ("midifile (src/midi)", "Copyright (c) 1999-2018, Craig Stuart Sapp"),
        ("pugixml (src/pugi)", "Copyright (c) 2006-2026 Arseny Kapoulkine"),
        ("jsonxx (src/json)", "Copyright (c) 2010 Hong Jiang"),
        ("miniz-cpp (include/zip)", "Copyright (c) 2014-2017 Thomas Fussell"),
        ("tuning-library (include/tuning-library)", "Copyright 2019-2020, Paul Walker"),
        ("CRC routines (src/crc)", "Copyright (c) 2000 by Michael Barr."),
        ("dirent (include/win32/win_dirent.h)", "Copyright (C) 2006-2012 Toni Ronkko"),
        ("Music and text font data (data)", "SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007"),
    ];

    /// <summary>The licences are those in fixtures/complex/SOURCES.md (from PDMX.csv); the synthetic and rejected scores stay test-only.</summary>
    public static readonly BundledScore[] BundledScores =
    [
        new("fur-elise-woo59.musicxml", "fur-elise.musicxml", "Für Elise (Beethoven)",
            "Beethoven, Bagatelle in A minor WoO 59 \"Für Elise\"", "CC0 1.0", "https://creativecommons.org/publicdomain/zero/1.0/"),
        new("chopin-nocturne-op9-no2.musicxml", "chopin-nocturne-op9-no2.musicxml", "Nocturne Op. 9 No. 2 (Chopin)",
            "Chopin, Nocturne in E-flat major Op. 9 No. 2", "Public Domain Mark 1.0", "https://creativecommons.org/publicdomain/mark/1.0/"),
        new("satie-gymnopedie-1.musicxml", "satie-gymnopedie-1.musicxml", "Gymnopédie No. 1 (Satie)",
            "Satie, Gymnopédie No. 1 (1888)", "CC0 1.0", "https://creativecommons.org/publicdomain/zero/1.0/"),
    ];

    public static readonly ThirdPartyComponent[] Components =
    [
        new("Verovio", "6.4.1", "GNU LGPL-3.0-or-later",
            "Music engraving: draws the score and its timing. Unmodified upstream source, built as a separate "
            + "verovio.dll that the app loads dynamically. You may replace verovio.dll with your own build of Verovio "
            + "(for example a modified one); the app's README explains how. The LGPL and GPL texts, the source "
            + "location and the notices of the components Verovio includes (jsonxx, pugixml, midifile, miniz-cpp, "
            + "tuning-library, dirent, CRC routines and its SIL OFL fonts) ship in the app's verovio folder.",
            $"https://github.com/rism-digital/verovio/tree/{VerovioTag}",
            "https://www.gnu.org/licenses/lgpl-3.0.html"),
        new("Windows App SDK (WinUI 3)", "2.7.0", "Microsoft Software License Terms",
            "Windows UI and app runtime, shipped with the app (self-contained).",
            "https://github.com/microsoft/WindowsAppSDK",
            "https://www.nuget.org/packages/Microsoft.WindowsAppSDK/2.7.0/License",
            Package: "Microsoft.WindowsAppSDK"),
        new("Win2D", "1.4.0", "Microsoft Software License Terms (NuGet package)",
            "Draws the score's SVG with Direct2D.",
            "https://github.com/microsoft/Win2D",
            "http://www.microsoft.com/web/webpi/eula/eula_win2d_10012014.htm",
            Package: "Microsoft.Graphics.Win2D"),
        new(".NET runtime", "10", "MIT",
            "Runtime and base libraries, shipped with the app (self-contained). Its third-party notices are in "
            + "THIRD-PARTY-NOTICES.TXT in the source repository.",
            "https://github.com/dotnet/runtime",
            "https://github.com/dotnet/runtime/blob/main/LICENSE.TXT"),
        new("Salamander Grand Piano V3", "3", "CC BY 3.0",
            "The piano sound (Demo, Listen, quick fixes, the on-screen and computer keyboard): samples by Alexander "
            + "Holm, trimmed to 30 notes x 4 velocity layers, mono 32 kHz Ogg Vorbis. Neither the author nor the "
            + "licensor endorses Piano Coach. The changes made and the license text ship in the app's Piano folder.",
            "https://github.com/sfzinstruments/SalamanderGrandPiano/tree/3382bf9496bba2486f5ab0de55a264d1dfc38404",
            "https://creativecommons.org/licenses/by/3.0/"),
        new("NAudio", "2.2.1", "MIT",
            "Plays the piano sound through WASAPI.",
            "https://github.com/naudio/NAudio",
            "https://github.com/naudio/NAudio/blob/master/license.txt",
            Package: "NAudio.Wasapi"),
        new("NVorbis", "0.10.5", "MIT",
            "Decodes the piano samples (Ogg Vorbis).",
            "https://github.com/NVorbis/NVorbis",
            "https://github.com/NVorbis/NVorbis/blob/master/LICENSE",
            Package: "NVorbis"),
        new("Microsoft GS Wavetable Synth", "Windows", "Part of Windows",
            "Plays the piano sound through Windows MIDI if the piano samples cannot be opened. Not shipped with the app.",
            "https://learn.microsoft.com/uwp/api/windows.devices.midi.midisynthesizer"),
        new("Bundled example scores", "", "Public domain",
            "Public-domain melodies in simple arrangements made for Piano Coach.",
            "https://github.com/lingfinchstudio/piano-coach/tree/main/fixtures/scores"),
        .. BundledScores.Select(s => new ThirdPartyComponent(s.Title, "", s.License,
            s.Work + ", from PDMX (public-domain MusicXML from MuseScore.com), unedited.",
            "https://github.com/lingfinchstudio/piano-coach/blob/main/fixtures/complex/SOURCES.md", s.LicenseUrl)),
    ];

    /// <summary>What <paramref name="c"/> is used for, in the UI language; the English text above is the source.</summary>
    public static string UseText(ThirdPartyComponent c, bool chinese) =>
        BundledScores.FirstOrDefault(s => s.Title == c.Name) is { } score
            ? Strings.Format(chinese, "UseBundledScore", score.Work)
            : Strings.Get(UseKey(c.Name), chinese);

    /// <summary>"UseNAudio": the string key of a component's use, from its name.</summary>
    public static string UseKey(string name) => "Use" + string.Concat(name.Where(char.IsLetterOrDigit));

    /// <summary>The component's name in the UI language: only the app's own description is translated.</summary>
    public static string NameText(ThirdPartyComponent c, bool chinese) =>
        c.Name == "Bundled example scores" ? Strings.Get("NameBundledExamples", chinese) : c.Name;

    /// <summary>The licence in the UI language: descriptive terms are translated, licence identifiers (MIT, CC0 1.0) are not.</summary>
    public static string LicenseText(ThirdPartyComponent c, bool chinese) => c.License switch
    {
        "Microsoft Software License Terms" => Strings.Get("LicenseMicrosoft", chinese),
        "Microsoft Software License Terms (NuGet package)" => Strings.Get("LicenseMicrosoftNuget", chinese),
        "Part of Windows" => Strings.Get("LicensePartOfWindows", chinese),
        "Public domain" => Strings.Get("LicensePublicDomain", chinese),
        _ => c.License,
    };
}
