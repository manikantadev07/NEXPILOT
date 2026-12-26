namespace NexPilot.Core;

public sealed record TrustedInstallEntry(
    string DisplayName,
    string WingetId,
    string StoreQuery,
    string OfficialUrl
);

public sealed record LinuxLessonStep(
    int StepNumber,
    string Command,
    string ExampleOutput,
    string ExplanationEn,
    string ExplanationTe
);

/// <summary>
/// Safe offline helper for:
///  1. Trusted software install catalog (Microsoft Store + official site + verified winget ID — NEVER installs silently!).
///  2. Interactive beginner Linux fundamentals tutor (read-only safe shell commands ONLY; zero arbitrary execution or offensive tools).
/// </summary>
public static class LinuxTutor
{
    public static readonly IReadOnlyDictionary<string, TrustedInstallEntry> TrustedApps =
        new Dictionary<string, TrustedInstallEntry>(StringComparer.OrdinalIgnoreCase)
        {
            ["blender"] = new("Blender", "BlenderFoundation.Blender", "Blender", "https://www.blender.org/download/"),
            ["unity"] = new("Unity Hub", "Unity.UnityHub", "Unity Hub", "https://unity.com/download"),
            ["unity hub"] = new("Unity Hub", "Unity.UnityHub", "Unity Hub", "https://unity.com/download"),
            ["unreal"] = new("Epic Games Launcher (Unreal Engine)", "EpicGames.EpicGamesLauncher", "Epic Games", "https://www.unrealengine.com/download"),
            ["unreal engine"] = new("Epic Games Launcher (Unreal Engine)", "EpicGames.EpicGamesLauncher", "Epic Games", "https://www.unrealengine.com/download"),
            ["chatgpt"] = new("ChatGPT", "9NT1R1C2HH7J", "ChatGPT", "https://openai.com/chatgpt/download/"),
            ["vs code"] = new("Visual Studio Code", "Microsoft.VisualStudioCode", "Visual Studio Code", "https://code.visualstudio.com/"),
            ["vscode"] = new("Visual Studio Code", "Microsoft.VisualStudioCode", "Visual Studio Code", "https://code.visualstudio.com/"),
            ["chrome"] = new("Google Chrome", "Google.Chrome", "Chrome", "https://www.google.com/chrome/"),
            ["google chrome"] = new("Google Chrome", "Google.Chrome", "Chrome", "https://www.google.com/chrome/"),
            ["vlc"] = new("VLC Media Player", "VideoLAN.VLC", "VLC", "https://www.videolan.org/vlc/"),
            ["obs"] = new("OBS Studio", "OBSProject.OBSStudio", "OBS Studio", "https://obsproject.com/download"),
            ["git"] = new("Git", "Git.Git", "Git", "https://git-scm.com/downloads"),
            ["python"] = new("Python 3", "Python.Python.3.12", "Python", "https://www.python.org/downloads/"),
            ["whatsapp"] = new("WhatsApp", "9NKSQGP7F2NH", "WhatsApp", "https://www.whatsapp.com/download"),
            ["kali"] = new("Kali Linux (WSL)", "KaliLinux.54290C8133FEE", "Kali Linux", "https://www.kali.org/docs/wsl/win-kex/"),
            ["kali linux"] = new("Kali Linux (WSL)", "KaliLinux.54290C8133FEE", "Kali Linux", "https://www.kali.org/docs/wsl/win-kex/"),
            ["ubuntu"] = new("Ubuntu (WSL)", "Canonical.Ubuntu", "Ubuntu", "https://ubuntu.com/desktop/wsl"),
            ["capcut"] = new("CapCut", "Bytedance.CapCut", "CapCut", "https://www.capcut.com/"),
            ["davinci"] = new("DaVinci Resolve", "", "DaVinci Resolve", "https://www.blackmagicdesign.com/products/davinciresolve"),
            ["gimp"] = new("GIMP", "GIMP.GIMP", "GIMP", "https://www.gimp.org/downloads/")
        };

    public static TrustedInstallEntry ResolveInstallEntry(string query)
    {
        var clean = (query ?? "").Trim().Trim('"', '\'', '.', '!', '?');
        if (TrustedApps.TryGetValue(clean, out var hit))
            return hit;
        var norm = CommandParser.NormalizeAppAlias(clean);
        if (TrustedApps.TryGetValue(norm, out hit))
            return hit;
        return new TrustedInstallEntry(
            DisplayName: clean,
            WingetId: "",
            StoreQuery: clean,
            OfficialUrl: $"https://www.google.com/search?q={Uri.EscapeDataString($"download {clean} official windows")}");
    }

    public static readonly IReadOnlyList<LinuxLessonStep> Lessons =
    [
        new(1, "pwd", "/home/learner",
            "Shows which folder you are currently inside (Print Working Directory).",
            "మీరు ప్రస్తుతం ఏ ఫోల్డర్‌లో ఉన్నారో చూపిస్తుంది (pwd)."),
        new(2, "ls -la", "drwxr-xr-x Documents  Downloads  notes.txt",
            "Lists all files and hidden files in the current folder.",
            "ప్రస్తుత ఫోల్డర్‌లోని అన్ని ఫైళ్లు, ఫోల్డర్లను చూపిస్తుంది (ls -la)."),
        new(3, "mkdir practice", "(created folder 'practice')",
            "Creates a new folder named 'practice'.",
            "'practice' అనే కొత్త ఫోల్డర్‌ను తయారు చేస్తుంది (mkdir practice)."),
        new(4, "cd practice", "/home/learner/practice",
            "Moves into the 'practice' folder.",
            "'practice' ఫోల్డర్ లోపలికి వెళ్తుంది (cd practice)."),
        new(5, "echo \"Hello Linux\" > hello.txt", "(saved text to hello.txt)",
            "Creates a text file called hello.txt with a greeting.",
            "hello.txt అనే ఫైల్‌లో 'Hello Linux' అని సేవ్ చేస్తుంది."),
        new(6, "cat hello.txt", "Hello Linux",
            "Reads and prints the contents of hello.txt.",
            "hello.txt లోని టెక్స్ట్‌ను చదివి చూపిస్తుంది (cat hello.txt)."),
        new(7, "whoami", "learner",
            "Prints your current Linux username.",
            "ప్రస్తుతం లాగిన్ అయిన యూజర్ పేరును చూపిస్తుంది (whoami)."),
        new(8, "uname -a", "Linux desktop 6.x x86_64 GNU/Linux",
            "Displays your Linux system and kernel version.",
            "మీ Linux సిస్టమ్ మరియు వెర్షన్ వివరాలను చూపిస్తుంది (uname -a).")
    ];

    public static (bool Matched, LinuxLessonStep? Next, string Feedback) EvaluatePractice(int currentStepIndex, string typedInput)
    {
        var idx = Math.Clamp(currentStepIndex, 0, Lessons.Count - 1);
        var step = Lessons[idx];
        var cleaned = (typedInput ?? "").Trim();
        var normTyped = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var normExpected = string.Join(' ', step.Command.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        if (string.Equals(normTyped, normExpected, StringComparison.OrdinalIgnoreCase))
        {
            var nextIdx = idx + 1;
            var next = nextIdx < Lessons.Count ? Lessons[nextIdx] : null;
            var doneMsg = next is null
                ? $"Great! Output: {step.ExampleOutput}. You completed all {Lessons.Count} beginner Linux lessons!"
                : $"Correct! Output: {step.ExampleOutput}. Next step ({next.StepNumber}/{Lessons.Count}): type '{next.Command}' — {next.ExplanationEn}";
            return (true, next, doneMsg);
        }

        return (false, step, $"Try typing exactly: {step.Command}. Hint: {step.ExplanationEn}");
    }
}
