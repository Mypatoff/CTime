namespace ClubControl.Shared.Games;

/// <summary>One Microsoft package that many games need.</summary>
/// <param name="FileName">What it is called on the server.</param>
/// <param name="Sha256">Checksum of the file as Microsoft offered it on 2026-12-23. Another one is accepted only with a valid Microsoft signature.</param>
/// <param name="Arguments">Installs it without a window and without a restart.</param>
/// <param name="SystemFiles">It is installed when these are in the Windows system folder (32-bit ones in SysWOW64).</param>
/// <param name="ProgramName">Or: when a program with these words in its name is installed.</param>
public sealed record GameHelper(string Id, string Name, bool Is64Bit, string Url, string FileName, string Sha256, string Arguments,
    string[] SystemFiles, string[]? ProgramName = null);

/// <summary>
/// "Install game helpers": the Visual C++ packages from 2005 to 2022 and the old DirectX files. Games copied from another PC
/// need them, because only a game's own installer would have brought them along.
/// </summary>
public static class GameHelpers
{
    public const string DirectXId = "directx";

    private const string Microsoft = "https://download.microsoft.com/download/";

    // The version of the DirectX package is found by the file names: the last one of each family plus every d3dx9, because
    // games bring only the one they need themselves.
    private static readonly string[] DirectXFiles = Enumerable.Range(24, 20).Select(n => $"d3dx9_{n}.dll")
        .Concat(["d3dx10_43.dll", "d3dx11_43.dll", "d3dcompiler_43.dll", "xinput1_3.dll", "x3daudio1_7.dll", "xaudio2_7.dll"])
        .ToArray();

    public static readonly IReadOnlyList<GameHelper> All = Build();

    /// <summary>The helpers a PC does not have.</summary>
    /// <param name="isSystemFile">Is this file in the 64-bit (true) or 32-bit (false) system folder?</param>
    /// <param name="programs">The names of the installed programs.</param>
    public static List<GameHelper> Missing(Func<bool, string, bool> isSystemFile, IReadOnlyCollection<string> programs) =>
        All.Where(helper => !IsInstalled(helper, isSystemFile, programs)).ToList();

    public static bool IsInstalled(GameHelper helper, Func<bool, string, bool> isSystemFile, IReadOnlyCollection<string> programs)
    {
        if (helper.Id == DirectXId)
            return helper.SystemFiles.All(file => isSystemFile(true, file) && isSystemFile(false, file));
        if (helper.ProgramName is null)
            return helper.SystemFiles.All(file => isSystemFile(helper.Is64Bit, file));

        // The 2005 and 2008 packages put nothing in the system folder. The 32-bit one of 2005 does not say that it is one.
        return programs.Any(program => helper.ProgramName.All(word => program.Contains(word, StringComparison.OrdinalIgnoreCase))
            && program.Contains("x64", StringComparison.OrdinalIgnoreCase) == helper.Is64Bit);
    }

    /// <summary>What an installer's exit code means: installed (perhaps only after a restart), or not.</summary>
    public static (bool Installed, bool NeedsRestart) ReadExitCode(int exitCode) => exitCode switch
    {
        0 => (true, false),
        1638 or 5100 => (true, false), // a newer one is already there
        3010 or 1641 => (true, true),
        _ => (false, false),
    };

    private static List<GameHelper> Build()
    {
        var all = new List<GameHelper>();
        foreach (var is64Bit in new[] { false, true })
        {
            var bits = is64Bit ? "x64" : "x86";

            void Add(string year, string url, string sha256, string arguments, string[] files, string[]? program = null) =>
                all.Add(new GameHelper($"vc{year}{bits}", $"Visual C++ {year} ({bits})", is64Bit, url, $"vcredist{year}_{bits}.exe", sha256, arguments, files, program));

            Add("2005", $"{Microsoft}8/B/4/8B42259F-5D70-43F4-AC2E-4B208FD8D66A/vcredist_{bits}.EXE", is64Bit ? "4487570bd86e2e1aac29db2a1d0a91eb63361fcaac570808eb327cd4e0e2240d" : "8648c5fc29c44b9112fe52f9a33f80e7fc42d10f3b5b42b2121542a13e44adfd",
                "/q", [], ["Visual C++ 2005"]);
            Add("2008", $"{Microsoft}5/D/8/5D8C65CB-C849-4025-8E95-C3966CAFD8AE/vcredist_{bits}.exe", is64Bit ? "c5e273a4a16ab4d5471e91c7477719a2f45ddadb76c7f98a38fa5074a6838654" : "8742bcbf24ef328a72d2a27b693cc7071e38d3bb4b9b44dec42aa3d2c8d61d92",
                "/q", [], ["Visual C++ 2008"]);
            Add("2010", $"{Microsoft}1/6/5/165255E7-1014-4D0A-B094-B6A430A6BFFC/vcredist_{bits}.exe", is64Bit ? "f3b7a76d84d23f91957aa18456a14b4e90609e4ce8194c5653384ed38dada6f3" : "99dce3c841cc6028560830f7866c9ce2928c98cf3256892ef8e6cf755147b0d8",
                "/q /norestart", ["msvcr100.dll", "msvcp100.dll"]);
            Add("2012", $"{Microsoft}1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_{bits}.exe", is64Bit ? "681be3e5ba9fd3da02c09d7e565adfa078640ed66a0d58583efad2c1e3cc4064" : "b924ad8062eaf4e70437c8be50fa612162795ff0839479546ce907ffa8d6e386",
                "/install /quiet /norestart", ["msvcr110.dll", "msvcp110.dll"]);
            Add("2013", is64Bit
                    ? "https://download.visualstudio.microsoft.com/download/pr/10912041/cee5d6bca2ddbcd039da727bf4acb48a/vcredist_x64.exe"
                    : "https://download.visualstudio.microsoft.com/download/pr/10912113/5da66ddebb0ad32ebd4b922fd82e8e25/vcredist_x86.exe", is64Bit ? "a4bba7701e355ae29c403431f871a537897c363e215cafe706615e270984f17c" : "53b605d1100ab0a88b867447bbf9274b5938125024ba01f5105a9e178a3dcdbd",
                "/install /quiet /norestart", ["msvcr120.dll", "msvcp120.dll"]);
            // "atomic_wait" came late in 2020: an older package under the same name is not enough for newer games.
            Add("2022", is64Bit
                    ? "https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe"
                    : "https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/0C09F2611660441084CE0DF425C51C11E147E6447963C3690F97E0B25C55ED64/VC_redist.x86.exe", is64Bit ? "cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b" : "0c09f2611660441084ce0df425c51c11e147e6447963c3690f97e0b25c55ed64",
                "/install /quiet /norestart", ["vcruntime140.dll", "msvcp140.dll", "msvcp140_atomic_wait.dll"]);
        }

        all.Add(new GameHelper(DirectXId, "DirectX (June 2010)", true,
            $"{Microsoft}8/4/A/84A35BF1-DAFE-4AE8-82AF-AD2AE20B6B14/directx_Jun2010_redist.exe", "directx_Jun2010.exe", "053f76dcbb28802e23341b6a787e3b0791c0fa5c8d4d011b1044172dbf89c73b", "/silent", DirectXFiles));
        return all;
    }
}
