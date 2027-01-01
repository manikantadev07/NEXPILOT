using System.Globalization;
using System.Text.RegularExpressions;

namespace NexPilot.Core;

public static partial class CommandParser
{
    public const int MaxTypeChars = 500_000; // Supports 5,000-15,000+ lines of code atomically in VS Code!
    public const int MaxScrollNotches = 30;

    private static readonly HashSet<string> StopPhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "stop", "stop it", "stop now", "stop that", "stop stop",
        "cancel", "cancel that", "abort", "halt", "freeze", "never mind", "nevermind",
        "ఆగు", "ఆపు", "ఆపేయ్", "ఆపేయి", "ఆపండి", "రద్దు", "వద్దు", "చాలు", "ఆగు ఆగు", "ఆపు ఆపు"
    };

    private static readonly HashSet<string> SendConfirmPhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "send now", "send it now", "yes send", "yes send now", "confirm send", "confirm",
        "ఇప్పుడు పంపు", "పంపు", "అవును పంపు", "పంపండి", "ఇప్పుడే పంపు"
    };

    private static readonly Dictionary<string, string> KnownSites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gmail"] = "https://mail.google.com",
        ["జిమెయిల్"] = "https://mail.google.com",
        ["google mail"] = "https://mail.google.com",
        ["youtube"] = "https://www.youtube.com",
        ["యూట్యూబ్"] = "https://www.youtube.com",
        ["google"] = "https://www.google.com",
        ["గూగుల్"] = "https://www.google.com",
        ["github"] = "https://github.com",
        ["canva"] = "https://www.canva.com",
        ["కాన్వా"] = "https://www.canva.com",
        ["photopea"] = "https://www.photopea.com",
        ["ఫోటోపీ"] = "https://www.photopea.com",
        ["whatsapp web"] = "https://web.whatsapp.com",
        ["వాట్సాప్ వెబ్"] = "https://web.whatsapp.com",
        ["chatgpt"] = "https://chatgpt.com",
        ["pixlr"] = "https://pixlr.com/express/",
        ["polyhaven"] = "https://polyhaven.com/models",
        ["sketchfab"] = "https://sketchfab.com/features/free-3d-models",
        ["pixabay sfx"] = "https://pixabay.com/sound-effects/",
        ["swiggy"] = "https://www.swiggy.com",
        ["స్విగ్గీ"] = "https://www.swiggy.com",
        ["zomato"] = "https://www.zomato.com",
        ["జొమాటో"] = "https://www.zomato.com",
        ["జోమాటో"] = "https://www.zomato.com"
    };

    private static readonly Dictionary<string, string> AppAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["కాలిక్యులేటర్"] = "Calculator",
        ["క్యాలిక్యులేటర్"] = "Calculator",
        ["క్యాల్కులేటర్"] = "Calculator",
        ["calc"] = "Calculator",
        ["calculator"] = "Calculator",
        ["నోట్ ప్యాడ్"] = "Notepad",
        ["నోట్‌ప్యాడ్"] = "Notepad",
        ["నోట్పాడ్"] = "Notepad",
        ["notepad"] = "Notepad",
        ["క్రోమ్"] = "Google Chrome",
        ["క్రోమ్ బ్రౌజర్"] = "Google Chrome",
        ["గూగుల్ క్రోమ్"] = "Google Chrome",
        ["chrome"] = "Google Chrome",
        ["chrome browser"] = "Google Chrome",
        ["google chrome"] = "Google Chrome",
        ["google chrome browser"] = "Google Chrome",
        ["ఎడ్జ్"] = "Microsoft Edge",
        ["ఎడ్జ్ బ్రౌజర్"] = "Microsoft Edge",
        ["edge"] = "Microsoft Edge",
        ["edge browser"] = "Microsoft Edge",
        ["microsoft edge"] = "Microsoft Edge",
        ["microsoft edge browser"] = "Microsoft Edge",
        ["brave"] = "Brave",
        ["brave browser"] = "Brave",
        ["ఫైల్ ఎక్స్ప్లోరర్"] = "File Explorer",
        ["ఫైల్ ఎక్స్‌ప్లోరర్"] = "File Explorer",
        ["explorer"] = "File Explorer",
        ["file explorer"] = "File Explorer",
        ["పెయింట్"] = "Paint",
        ["paint"] = "Paint",
        ["సెట్టింగ్స్"] = "Settings",
        ["settings"] = "Settings",
        ["వర్డ్"] = "Word",
        ["word"] = "Word",
        ["microsoft word"] = "Word",
        ["ఎక్సెల్"] = "Excel",
        ["excel"] = "Excel",
        ["microsoft excel"] = "Excel",
        ["powerpoint"] = "PowerPoint",
        ["పవర్ పాయింట్"] = "PowerPoint",
        ["పవర్‌పాయింట్"] = "PowerPoint",
        ["ppt"] = "PowerPoint",
        ["firefox"] = "Firefox",
        ["ఫైర్‌ఫాక్స్"] = "Firefox",
        ["whatsapp"] = "WhatsApp",
        ["వాట్సాప్"] = "WhatsApp",
        ["vs code"] = "Visual Studio Code",
        ["vscode"] = "Visual Studio Code",
        ["visual studio code"] = "Visual Studio Code",
        ["vn"] = "VN",
        ["vn editor"] = "VN",
        ["విఎన్"] = "VN",
        ["premiere pro"] = "Adobe Premiere Pro",
        ["premiere"] = "Adobe Premiere Pro",
        ["adobe premiere"] = "Adobe Premiere Pro",
        ["ప్రీమియర్ ప్రో"] = "Adobe Premiere Pro",
        ["capcut"] = "CapCut",
        ["photoshop"] = "Adobe Photoshop",
        ["ఫోటోషాప్"] = "Adobe Photoshop",
        ["davinci"] = "DaVinci Resolve",
        ["davinci resolve"] = "DaVinci Resolve",
        ["blender"] = "Blender",
        ["బ్లెండర్"] = "Blender",
        ["unity"] = "Unity Hub",
        ["యూనిటీ"] = "Unity Hub",
        ["unreal"] = "Unreal Engine",
        ["unreal engine"] = "Unreal Engine",
        ["ue5"] = "Unreal Engine",
        ["ue"] = "Unreal Engine",
        ["అన్రియల్"] = "Unreal Engine",
        ["అన్రియల్ ఇంజిన్"] = "Unreal Engine",
        ["pictures"] = "Pictures",
        ["పిక్చర్స్"] = "Pictures",
        ["videos"] = "Videos",
        ["వీడియోస్"] = "Videos",
        ["downloads"] = "Downloads",
        ["డౌన్లోడ్స్"] = "Downloads",
        ["documents"] = "Documents",
        ["డాక్యుమెంట్స్"] = "Documents",
        ["microsoft store"] = "Microsoft Store",
        ["windows store"] = "Microsoft Store",
        ["store"] = "Microsoft Store",
        ["మైక్రోసాఫ్ట్ స్టోర్"] = "Microsoft Store"
    };

    public static bool IsStopCommand(string? text)
    {
        var norm = NormalizePhrase(text);
        if (string.IsNullOrEmpty(norm)) return false;
        if (StopPhrases.Contains(norm)) return true;
        // Handle polite prefixes/suffixes
        norm = Regex.Replace(norm, @"^(hey|ok|okay|please|nexpilot|nex pilot|దయచేసి)\s+", "", RegexOptions.IgnoreCase);
        norm = Regex.Replace(norm, @"\s+(please|nexpilot|nex pilot|దయచేసి)$", "", RegexOptions.IgnoreCase).Trim();
        return StopPhrases.Contains(norm);
    }

    public static bool IsSendConfirmation(string? text)
    {
        var norm = NormalizePhrase(text);
        return !string.IsNullOrEmpty(norm) && SendConfirmPhrases.Contains(norm);
    }

    public static string NormalizeAppAlias(string name)
    {
        var clean = name.Trim().Trim('"', '\'', '.', '!', '?');
        return AppAliases.TryGetValue(clean, out var canonical) ? canonical : clean;
    }

    /// <summary>
    /// Fast deterministic parser for clear local Telugu/English commands.
    /// Returns null when the request needs Gemini (complex drafting/reasoning).
    /// </summary>
    public static ActionProposal? TryParseLocal(string input, long generation, string? callId = null)
    {
        var raw = (input ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        var id = callId ?? $"local-{Guid.NewGuid():N}";

        if (IsStopCommand(raw))
            return new ActionProposal(id, ActionType.Cancel, generation, Reason: "stop command");

        if (IsSendConfirmation(raw))
            return null; // Handled exclusively by the active EmailReviewDraft gate!

        var lower = raw.TrimEnd('.', '!', '?').Trim();

        // If the user gave a chained multi-step instruction (e.g. "Open Chrome, search GitHub, open my repo"),
        // EXCEPT direct Blender/Unity/Linux/Install phrases which have dedicated ultra-fast local handlers!
        var studioAction = TryParse3DStudioCommand(id, raw, lower, generation);
        if (studioAction is not null) return studioAction;

        var v16Action = TryParseV16ProductivityCommand(id, raw, lower, generation);
        if (v16Action is not null) return v16Action;

        if (IsLikelyMultiStepGoal(lower))
            return new ActionProposal(id, ActionType.RunAgentGoal, generation, Text: raw);

        // Window control (minimize / maximize / restore / close) — English & Telugu
        var winAct = TryParseWindowAction(id, lower, generation);
        if (winAct is not null) return winAct;

        // Read visible screen / webpage text
        if (Regex.IsMatch(lower, @"^(?:read|summarize|explain)\s+(?:the\s+|this\s+)?(?:screen|page|window|webpage|content)$", RegexOptions.IgnoreCase) ||
            lower.Contains("స్క్రీన్ చదువు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("పేజీ చదువు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("స్క్రీన్ మీద ఏముంది", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.ReadScreenText, generation);

        // Scroll Telugu / English (including Reels / Shorts / feed swipe & చెయ్ spelling!)
        if (lower.Contains("కొంచెం పైకి", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(lower, @"^scroll\s+up\s+(a\s+(little(\s+bit)?|bit)|gently|slightly)$", RegexOptions.IgnoreCase))
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: "up", Amount: 2);
        if (lower.Contains("కొంచెం కిందకి", StringComparison.OrdinalIgnoreCase) || lower.Contains("కొంచెం క్రిందకి", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(lower, @"^scroll\s+down\s+(a\s+(little(\s+bit)?|bit)|gently|slightly)$", RegexOptions.IgnoreCase))
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: "down", Amount: 2);

        if (Regex.IsMatch(lower, @"^(?:keep\s+scrolling|scroll\s+continuously)(?:\s+(?:the\s+)?(?:reels?|shorts?|feed|page))?(?:\s+(down|up))?$", RegexOptions.IgnoreCase) ||
            lower.Contains("రీల్స్ స్క్రోల్", StringComparison.OrdinalIgnoreCase))
        {
            var dir = lower.EndsWith("up", StringComparison.OrdinalIgnoreCase) ? "up" : "down";
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: dir, Amount: 4, Continuous: true);
        }

        if (Regex.IsMatch(lower, @"^(?:next\s+(?:reel|short|video)|swipe\s+up|scroll\s+(?:down\s+)?(?:the\s+)?(?:reels?|shorts?|feed))$", RegexOptions.IgnoreCase) ||
            lower.Contains("నెక్స్ట్ రీల్", StringComparison.OrdinalIgnoreCase) || lower.Contains("తదుపరి రీల్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("నెక్స్ట్ షార్ట్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: "down", Amount: 6);

        if (Regex.IsMatch(lower, @"^(?:(?:previous|prev)\s+(?:reel|short|video)|swipe\s+down|scroll\s+up\s+(?:the\s+)?(?:reels?|shorts?|feed))$", RegexOptions.IgnoreCase) ||
            lower.Contains("ముందు రీల్", StringComparison.OrdinalIgnoreCase) || lower.Contains("పాత రీల్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: "up", Amount: 6);

        if (lower.Equals("పైకి స్క్రోల్ చేయి", StringComparison.OrdinalIgnoreCase) || lower.Equals("పైకి స్క్రోల్ చెయ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("పైకి స్క్రోల్", StringComparison.OrdinalIgnoreCase) || lower.Equals("పైకి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("పైకి వెళ్ళు", StringComparison.OrdinalIgnoreCase) || lower.Equals("page up", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: "up", Amount: lower.Contains("page") ? 8 : 4);

        if (lower.Equals("కిందకి స్క్రోల్ చేయి", StringComparison.OrdinalIgnoreCase) || lower.Equals("కిందకి స్క్రోల్ చెయ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("క్రిందకి స్క్రోల్ చేయి", StringComparison.OrdinalIgnoreCase) || lower.Equals("క్రిందకి స్క్రోల్ చెయ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("కిందకి స్క్రోల్", StringComparison.OrdinalIgnoreCase) || lower.Equals("స్క్రోల్ చెయ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("స్క్రోల్ చేయి", StringComparison.OrdinalIgnoreCase) || lower.Equals("కిందకి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("page down", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: "down", Amount: lower.Contains("page") ? 8 : 4);

        var scrollMatch = Regex.Match(lower, @"^scroll\s+(up|down)(?:\s+(\d{1,2}))?(?:\s+(pages?|times|lines|notches))?$", RegexOptions.IgnoreCase);
        if (scrollMatch.Success)
        {
            var dir = scrollMatch.Groups[1].Value.ToLowerInvariant();
            var num = scrollMatch.Groups[2].Success ? int.Parse(scrollMatch.Groups[2].Value, CultureInfo.InvariantCulture) : 3;
            var isPages = scrollMatch.Groups[3].Value.StartsWith("page", StringComparison.OrdinalIgnoreCase);
            var amount = Math.Clamp(isPages ? num * 8 : num, 1, MaxScrollNotches);
            return new ActionProposal(id, ActionType.Scroll, generation, Direction: dir, Amount: amount);
        }

        // Compose / open Gmail draft request shortcut
        if (Regex.IsMatch(lower, @"^(compose|new|write)\s+(an?\s+)?email$", RegexOptions.IgnoreCase) ||
            lower.Equals("ఈమెయిల్ రాయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("మెయిల్ రాయి", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.DraftEmail, generation, To: "", Subject: "", Body: "");

        // YouTube search / change search (Telugu & English)
        var ytSearch = TryParseYouTubeSearch(id, lower, generation);
        if (ytSearch is not null) return ytSearch;

        // Play video on screen / YouTube (Telugu & English)
        var ytPlay = TryParsePlayVideo(id, lower, generation);
        if (ytPlay is not null) return ytPlay;

        // Browser tab switching (Telugu & English)
        var tabSwitch = TryParseTabSwitch(id, lower, generation);
        if (tabSwitch is not null) return tabSwitch;

        // YouTube / video quick buttons (Like, Dislike, Subscribe, Share, Skip Ad, Comments, Fullscreen)
        var ytBtn = TryParseYouTubeButton(id, lower, generation);
        if (ytBtn is not null) return ytBtn;

        // Key presses / safe navigation shortcuts (including voice "back" / "వెనక్కి వెళ్ళు"!)
        if (Regex.IsMatch(lower, @"^(?:press\s+)?enter$", RegexOptions.IgnoreCase) ||
            lower.Equals("ఎంటర్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ఎంటర్ నొక్కు", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "enter");

        if (Regex.IsMatch(lower, @"^(?:go\s+back|navigate\s+back|back)$", RegexOptions.IgnoreCase) ||
            lower.Equals("వెనక్కి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("వెనక్కి వెళ్ళు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("వెనుకకు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("వెనుకకు వెళ్ళు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("వెనక్కు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("బ్యాక్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("బ్యాక్ కి వెళ్ళు", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "alt+left", Reason: "navigate back");

        if (Regex.IsMatch(lower, @"^(?:go\s+forward|navigate\s+forward|forward)$", RegexOptions.IgnoreCase) ||
            lower.Equals("ముందుకు వెళ్ళు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ఫార్వర్డ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "alt+right", Reason: "navigate forward");

        if (Regex.IsMatch(lower, @"^(?:press\s+)?escape$", RegexOptions.IgnoreCase) ||
            lower.Equals("ఎస్కేప్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "escape");

        // Real Windows system volume control (English & Telugu)
        var vol = TryParseSystemVolume(id, lower, generation);
        if (vol is not null) return vol;

        // Real Windows screen brightness control (English & Telugu)
        var br = TryParseSystemBrightness(id, lower, generation);
        if (br is not null) return br;

        // Real Windows battery / charge percentage query (English & Telugu)
        if (Regex.IsMatch(lower, @"\b(battery|charge)\b", RegexOptions.IgnoreCase) &&
            Regex.IsMatch(lower, @"\b(percent|percentage|level|status|how\s+much|left|remaining)\b", RegexOptions.IgnoreCase) ||
            lower.Equals("battery", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("చార్జ్ ఎంత", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("బ్యాటరీ ఎంత", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("చార్జింగ్ ఎంత", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.BatteryStatus, generation);

        // Replace / change text visibly (Ctrl+A + Backspace + Type)
        var replaceMatch = Regex.Match(raw, @"^(?:change\s+(?:the\s+)?text\s+to|replace\s+(?:text\s+)?with|clear\s+and\s+type|టెక్స్ట్\s*మార్చు)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (replaceMatch.Success)
        {
            var rText = Unquote(replaceMatch.Groups[1].Value.Trim());
            return new ActionProposal(id, ActionType.TypeText, generation, Text: rText, ClearExisting: true);
        }

        // Type / dictate explicit text (preserves Telugu combining characters & punctuation)
        var typeMatch = Regex.Match(raw, @"^(?:type|టైప్\s*చేయి|టైప్)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (typeMatch.Success)
        {
            var text = Unquote(typeMatch.Groups[1].Value.Trim());
            return new ActionProposal(id, ActionType.TypeText, generation, Text: text);
        }

        // On-screen visual teaching / annotation ("where is Export?", "show me New Project in VN", "ఎక్స్‌పోర్ట్ ఎక్కడ ఉంది")
        // Runs BEFORE TryParseClickCommand so teaching requests point WITHOUT clicking!
        var teachAction = TryParseTeachingAnnotationCommand(id, raw, lower, generation);
        if (teachAction is not null) return teachAction;

        // Click / double-click / right-click / tap / move mouse (English, Telugu, Romanized Telugu — prefix & suffix!)
        // Runs BEFORE VideoIntentParser so "VN లో New Project క్లిక్ చెయ్" clicks the button instead of routing to EditVideo!
        var clickAction = TryParseClickCommand(id, raw, lower, generation);
        if (clickAction is not null) return clickAction;

        // Rich compound voice-controlled video editing studio requests (before bare OpenApp & YouTube shortcuts!)
        if (VideoIntentParser.IsCompoundOrStudioCommand(raw))
            return new ActionProposal(id, ActionType.EditVideo, generation, Text: raw);

        // Rich multilingual photo-editing studio requests (before bare OpenApp so "ఫొటోను Photoshop లో ఓపెన్ చెయ్యి..." routes to PhotoStudio!)
        // Narrow simple shortcuts ("enhance my photo", "remove background from photo", "create youtube thumbnail") keep their legacy mode labels.
        bool isSimpleLegacyPhotoShortcut =
            Regex.IsMatch(lower, @"^(?:enhance|upscale|sharpen|improve|fix|brighten)\s+(?:the\s+|my\s+|latest\s+)?(?:photo|image|picture|pic)$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(lower, @"^(?:remove|erase|delete)\s+(?:the\s+)?(?:photo|image|picture)?\s*background(?:\s+from\s+(?:the\s+|my\s+)?(?:photo|image|picture))?$", RegexOptions.IgnoreCase) ||
            lower is "ఫోటో ఎన్‌హాన్స్ చెయ్" or "ఫోటో ఎన్‌హాన్స్ చేయి" or "ఫోటో క్వాలిటీ పెంచు";
        if (!isSimpleLegacyPhotoShortcut && PhotoIntentParser.IsRichPhotoEditCommand(raw))
            return new ActionProposal(id, ActionType.EditPhoto, generation, Direction: "studio", Text: raw);

        // Strip optional polite/device prefixes ("నా ల్యాప్‌టాప్‌లో", "on my laptop", "can you", "hey nexpilot")
        var openBody = Regex.Replace(
            lower,
            @"^(?:(?:hey|ok|okay|hi|please|can\s+you|could\s+you|will\s+you|nexpilot|nex\s+pilot|దయచేసి|నా\s*(?:ల్యాప్‌టాప్|ల్యాప్టాప్|లాప్టాప్|కంప్యూటర్|పీసీ)[\u200c\u200d]?లో|ఈ\s*(?:ల్యాప్‌టాప్|ల్యాప్టాప్|లాప్టాప్|కంప్యూటర్|పీసీ)[\u200c\u200d]?లో|on\s+(?:my|this)\s+(?:laptop|pc|computer|desktop))[\s,]+)+",
            "",
            RegexOptions.IgnoreCase).Trim();

        // Telugu & Romanized Telugu "<app> ఓపెన్ చేయి/చెయ్యి/చేయగలవా/తెరువు/open chey/cheyi"
        var teOpen = Regex.Match(openBody, @"^(.+?)\s+(?:యాప్\s*|బ్రౌజర్\s*)?(?:ఓపెన్\s*(?:చేయి|చెయ్|చెయ్యి|చేయండి|చేయగలవా|చెయ్యగలవా|చేయు|చెయ్వా|చేస్తావా)|ఓపెన్|తెరువు|తెరవండి|తెరవగలవా|స్టార్ట్\s*(?:చేయి|చెయ్|చెయ్యి)|లాంచ్\s*(?:చేయి|చెయ్|చెయ్యి)|open\s*(?:chey[iy]?|cheyyi|cheyandi|cheyagalava|cheyava|chesta?va))$", RegexOptions.IgnoreCase);
        if (teOpen.Success)
        {
            var appTarget = teOpen.Groups[1].Value.Trim();
            if (openBody.Contains("బ్రౌజర్", StringComparison.OrdinalIgnoreCase) && !appTarget.Contains("బ్రౌజర్", StringComparison.OrdinalIgnoreCase))
                appTarget += " బ్రౌజర్";
            return ResolveOpenTarget(id, appTarget, generation);
        }

        // English "open/launch/start <app or site>" (strips trailing "app" / "application" / "please")
        var enOpen = Regex.Match(openBody, @"^(?:open|launch|start)\s+(?:the\s+)?(.+?)(?:\s+(?:app|application|please|now|on\s+my\s+laptop|for\s+me))*$", RegexOptions.IgnoreCase);
        if (enOpen.Success)
        {
            return ResolveOpenTarget(id, enOpen.Groups[1].Value.Trim(), generation);
        }

        // Direct web/Google search (zero AI API needed — opens browser immediately!)
        var googleMatch = Regex.Match(lower, @"^(?:search\s+(?:google\s+)?for|google\s+(?:search\s+)?|check\s+(?:online|google|browser)\s+(?:for|about)\s+)(.+)$", RegexOptions.IgnoreCase);
        if (googleMatch.Success)
        {
            var q = Unquote(googleMatch.Groups[1].Value.Trim());
            if (!string.IsNullOrWhiteSpace(q))
                return new ActionProposal(id, ActionType.OpenSite, generation, Target: "Google", Url: $"https://www.google.com/search?q={Uri.EscapeDataString(q)}");
        }
        var teGoogle = Regex.Match(lower, @"^(?:గూగుల్[\u200c\u200d]?(?:లో)?|బ్రౌజర్[\u200c\u200d]?(?:లో)?)\s+(.+?)\s+(?:సెర్చ్\s*చేయి|వెతుకు|చూడు|చెప్పు)$", RegexOptions.IgnoreCase);
        if (teGoogle.Success)
        {
            var q = Unquote(teGoogle.Groups[1].Value.Trim());
            if (!string.IsNullOrWhiteSpace(q))
                return new ActionProposal(id, ActionType.OpenSite, generation, Target: "Google", Url: $"https://www.google.com/search?q={Uri.EscapeDataString(q)}");
        }

        return null;
    }

    private static string NormalizeClickTargetLabel(string raw)
    {
        var s = raw.Trim().Trim('"', '\'', '“', '”', '‘', '’', '.', '!', '?');
        s = Regex.Replace(s, @"^(?:the|a|an|on|at|button|option|icon|tab|item|మీద|పై|బటన్|ఆప్షన్)\s+", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+(?:on\s+(?:the\s+)?screen|button|btn|option|icon|tile|card|menu\s*item|item|అనే\s*బటన్|బటన్|ఆప్షన్|ఐకాన్|మీద|పై|ని|ను|కి|నుంచి)$", "", RegexOptions.IgnoreCase).Trim();
        s = Regex.Replace(s, @"^(?:the|a|an)\s+", "", RegexOptions.IgnoreCase).Trim();
        return s.ToLowerInvariant() switch
        {
            "న్యూ ప్రాజెక్ట్" or "కొత్త ప్రాజెక్ట్" or "new project" => "New Project",
            "ఎక్స్‌పోర్ట్" or "ఎక్స్పోర్ట్" or "export" => "Export",
            "ఇంపోర్ట్" or "import" => "Import",
            "సేవ్" or "save" => "Save",
            "ఓపెన్" or "open" => "Open",
            "క్రియేట్" or "create" => "Create",
            "నెక్స్ట్" or "next" => "Next",
            "బ్యాక్" or "back" => "Back",
            "ఓకే" or "ok" => "OK",
            "క్యాన్సిల్" or "cancel" => "Cancel",
            "డన్" or "done" => "Done",
            "సెట్టింగ్స్" or "settings" => "Settings",
            "ఫైల్" or "file" => "File",
            "ప్లే" or "play" => "Play",
            "పాజ్" or "pause" => "Pause",
            "యాడ్" or "add" => "Add",
            "సెలెక్ట్" or "select" => "Select",
            _ => s
        };
    }

    private static ActionProposal? TryParseTeachingAnnotationCommand(string id, string raw, string lower, long generation)
    {
        // Exclude system listing / battery / generic prose questions
        if (lower.Contains("open apps") || lower.Contains("running apps") || lower.Contains("running windows") ||
            lower.Contains("taskbar") || lower.Contains("battery") || lower.Contains("charge") ||
            lower.Contains("how to ") || lower.Contains("how do i "))
            return null;

        string? appHint = null;
        string body = lower;

        var leadApp = Regex.Match(raw, @"^(?<app>vn(?:\s+editor)?|capcut|premiere(?:\s+pro)?|davinci(?:\s+resolve)?|resolve|blender|unity|photoshop|chrome|edge|notepad|settings|explorer)\s*(?:లో|లొ|lo|inside|in)\s+(?<rest>.+)$", RegexOptions.IgnoreCase);
        if (leadApp.Success)
        {
            appHint = NormalizeAppAlias(leadApp.Groups["app"].Value.Trim());
            body = leadApp.Groups["rest"].Value.TrimEnd('.', '!', '?').Trim();
        }
        else
        {
            var trailApp = Regex.Match(raw, @"^(?<rest>.+?)\s+(?:in|inside|on)\s+(?<app>vn(?:\s+editor)?|capcut|premiere(?:\s+pro)?|davinci(?:\s+resolve)?|resolve|blender|unity|photoshop|chrome|edge|notepad|settings)$", RegexOptions.IgnoreCase);
            if (trailApp.Success && (lower.Contains("where is") || lower.Contains("show me") || lower.Contains("point to") || lower.Contains("highlight") || lower.Contains("annotate") || lower.Contains("ఎక్కడ")))
            {
                appHint = NormalizeAppAlias(trailApp.Groups["app"].Value.Trim());
                body = trailApp.Groups["rest"].Value.TrimEnd('.', '!', '?').Trim();
            }
        }

        var enTeach = Regex.Match(body, @"^(?:please\s+)?(?:where\s+is|show\s+me(?:\s+where)?|point\s+(?:to|at)|highlight|annotate|circle|locate)\s+(?:the\s+)?(.+?)(?:\s+(?:button|option|icon|tab|is))?$", RegexOptions.IgnoreCase);
        if (enTeach.Success)
        {
            var target = NormalizeClickTargetLabel(enTeach.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(target) && target.Length <= 120)
                return new ActionProposal(id, ActionType.HighlightTarget, generation, Target: target, Reason: appHint);
        }

        var teTeach = Regex.Match(body, @"^(.+?)\s*(?:బటన్|ఆప్షన్|ఐకాన్|ట్యాబ్)?\s*(?:ఎక్కడ\s*ఉంది|ఎక్కడుంది|ఎక్కడ|చూపించు|చూపించండి|హైలైట్\s*చేయి|హైలైట్\s*చెయ్|ఎక్కడో\s*చూపించు)$", RegexOptions.IgnoreCase);
        if (teTeach.Success)
        {
            var target = NormalizeClickTargetLabel(teTeach.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(target) && target.Length <= 120)
                return new ActionProposal(id, ActionType.HighlightTarget, generation, Target: target, Reason: appHint);
        }

        return null;
    }

    private static ActionProposal? TryParseClickCommand(string id, string raw, string lower, long generation)
    {
        // Never intercept questions ("how to click X" / "New Project ఎలా క్లిక్ చేయాలి")
        if (lower.Contains("how to ") || lower.Contains("how do i ") || lower.Contains("ఎలా చేయాలి") || lower.Contains("ఎలా క్లిక్"))
            return null;

        ActionType mode = ActionType.ClickScreenTarget;
        string? appHint = null;
        string body = lower;

        // Detect optional double/right click or hover intent
        bool isDouble = lower.Contains("double click") || lower.Contains("double-click") || lower.Contains("డబుల్ క్లిక్") || lower.Contains("డబుల్ ట్యాప్");
        bool isRight = lower.Contains("right click") || lower.Contains("right-click") || lower.Contains("రైట్ క్లిక్");
        bool isMove = Regex.IsMatch(lower, @"^(?:move\s+(?:the\s+)?mouse\s+to|hover(?:\s+over|\s+on)?)\s+", RegexOptions.IgnoreCase);
        if (isDouble) mode = ActionType.DoubleClickScreenTarget;
        else if (isRight) mode = ActionType.RightClickScreenTarget;
        else if (isMove) mode = ActionType.MoveMouseToTarget;

        // Optional leading app context: "VN లో ...", "VN lo ...", "in VN ...", "Blender లో ..."
        var leadAppTe = Regex.Match(raw, @"^(?<app>vn(?:\s+editor)?|capcut|premiere(?:\s+pro)?|davinci(?:\s+resolve)?|resolve|blender|unity|photoshop|chrome|edge|notepad|settings|explorer)\s*(?:లో|లొ|lo|inside|in)\s+(?<rest>.+)$", RegexOptions.IgnoreCase);
        if (leadAppTe.Success)
        {
            appHint = NormalizeAppAlias(leadAppTe.Groups["app"].Value.Trim());
            body = leadAppTe.Groups["rest"].Value.TrimEnd('.', '!', '?').Trim();
        }
        else
        {
            var trailApp = Regex.Match(raw, @"^(?<rest>.+?)\s+(?:in|inside|on)\s+(?<app>vn(?:\s+editor)?|capcut|premiere(?:\s+pro)?|davinci(?:\s+resolve)?|resolve|blender|unity|photoshop|chrome|edge|notepad|settings)$", RegexOptions.IgnoreCase);
            if (trailApp.Success && (lower.Contains("click") || lower.Contains("tap") || lower.Contains("press") || lower.Contains("select")))
            {
                appHint = NormalizeAppAlias(trailApp.Groups["app"].Value.Trim());
                body = trailApp.Groups["rest"].Value.TrimEnd('.', '!', '?').Trim();
            }
        }

        var bLow = body.ToLowerInvariant();
        if (isMove)
        {
            var mv = Regex.Match(body, @"^(?:move\s+(?:the\s+)?mouse\s+to|hover(?:\s+over|\s+on)?)\s+(?:the\s+)?(.+)$", RegexOptions.IgnoreCase);
            if (mv.Success)
            {
                var target = NormalizeClickTargetLabel(mv.Groups[1].Value);
                if (!string.IsNullOrWhiteSpace(target))
                    return new ActionProposal(id, mode, generation, Target: target, Reason: appHint);
            }
        }

        // Prefix: "click (on) X", "tap X", "press X button", "double click X", "right click X", "select X button/option", "క్లిక్ చెయ్ X"
        var screenClickMatch = Regex.Match(body, @"^(?:please\s+)?(?:(?:double|right)[\s-]+)?(?:click|tap|press|hit|select)(?:\s+(?:on|the))*\s+(.+?)(?:\s+on\s+(?:the\s+)?screen)?$", RegexOptions.IgnoreCase);
        if (screenClickMatch.Success)
        {
            var rawT = screenClickMatch.Groups[1].Value.Trim();
            // Don't hijack "click next tab" or "press enter" (handled earlier!) or bare "press ctrl+s"
            if (Regex.IsMatch(rawT, @"^(?:ctrl|alt|shift)\+", RegexOptions.IgnoreCase))
                return null;
            var target = NormalizeClickTargetLabel(rawT);
            if (!string.IsNullOrWhiteSpace(target) && target.Length <= 120)
                return new ActionProposal(id, mode, generation, Target: target, Reason: appHint);
        }

        var tePrefix = Regex.Match(body, @"^(?:స్క్రీన్\s*మీద\s+)?(?:డబుల్\s+|రైట్\s+)?(?:క్లిక్\s*చేయి|క్లిక్\s*చెయ్|క్లిక్\s*చేయండి|క్లిక్|నొక్కు|ప్రెస్\s*చేయి|ప్రెస్\s*చెయ్)\s+(.+)$", RegexOptions.IgnoreCase);
        if (tePrefix.Success)
        {
            var target = NormalizeClickTargetLabel(tePrefix.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(target))
                return new ActionProposal(id, mode, generation, Target: target, Reason: appHint);
        }

        // Suffix (natural Telugu & Romanized Telugu!):
        // "New Project button click cheyi", "New Project click", "న్యూ ప్రాజెక్ట్ బటన్ క్లిక్ చెయ్", "New Project మీద క్లిక్ చేయి", "New Project నొక్కు"
        var suffixTe = Regex.Match(body, @"^(?:స్క్రీన్\s*మీద\s+)?(.+?)\s*(?:మీద|పై|ని|ను)?\s*(?:డబుల్\s+|రైట్\s+)?(?:క్లిక్\s*చేయి|క్లిక్\s*చెయ్|క్లిక్\s*చేయండి|క్లిక్|నొక్కు|నొక్కండి|ప్రెస్\s*చేయి|ప్రెస్\s*చెయ్|ట్యాప్\s*చేయి|ట్యాప్\s*చెయ్|click\s*chey[iy]?|click\s*cheyandi|double[\s-]*click\s*chey[iy]?|right[\s-]*click\s*chey[iy]?|tap\s*chey[iy]?|press\s*chey[iy]?|click)$", RegexOptions.IgnoreCase);
        if (suffixTe.Success && !bLow.StartsWith("how "))
        {
            var rawT = suffixTe.Groups[1].Value.Trim();
            // Strip "అనే" ("New Project అనే బటన్ క్లిక్ చెయ్")
            rawT = Regex.Replace(rawT, @"\s+అనే\s+(?:బటన్|ఆప్షన్|ఐకాన్|ట్యాబ్).*$", "", RegexOptions.IgnoreCase).Trim();
            var target = NormalizeClickTargetLabel(rawT);
            if (!string.IsNullOrWhiteSpace(target) && target.Length <= 120)
                return new ActionProposal(id, mode, generation, Target: target, Reason: appHint);
        }

        // "open VN and click New Project" stays multi-step ONLY if no direct target; if it's strictly "open X and click Y", keep agent loop!
        return null;
    }

    private static ActionProposal? TryParse3DStudioCommand(string id, string raw, string lower, long generation)
    {
        // Search / download free base 3D models
        var assetSearch = Regex.Match(lower, @"^(?:find|search|download|get)\s+(?:free\s+|base\s+|basic\s+)?(?:3d\s+)?(?:models?|assets?)\s+(?:of|for)?\s*(.+)$", RegexOptions.IgnoreCase);
        if (assetSearch.Success)
        {
            var q = Unquote(assetSearch.Groups[1].Value.Trim());
            if (!string.IsNullOrWhiteSpace(q))
                return new ActionProposal(id, ActionType.Search3DAssets, generation, Text: q);
        }
        var teAsset = Regex.Match(lower, @"^(.+?)\s+(?:3d\s*|3డి\s*)?(?:మోడల్|మోడల్స్|అసెట్)\s+(?:డౌన్లోడ్\s*చేయి|వెతుకు|డౌన్లోడ్)$", RegexOptions.IgnoreCase);
        if (teAsset.Success)
        {
            var q = Unquote(teAsset.Groups[1].Value.Trim());
            if (!string.IsNullOrWhiteSpace(q))
                return new ActionProposal(id, ActionType.Search3DAssets, generation, Text: q);
        }

        // Import latest downloaded 3D model into Blender or Unity
        var impMatch = Regex.Match(lower, @"^import\s+(?:the\s+|latest\s+|downloaded\s+)?(?:3d\s+)?(?:model|asset|file)\s*(.*)\s+into\s+(blender|unity)$", RegexOptions.IgnoreCase);
        if (impMatch.Success)
            return new ActionProposal(id, ActionType.Import3DAsset, generation, Target: impMatch.Groups[2].Value.ToLowerInvariant(), Text: impMatch.Groups[1].Value.Trim());

        // Non-destructive edit of latest Blender scene/model (English + Telugu)
        var bEditEn = Regex.Match(raw, @"^(?:edit|modify|recolor|relight|tweak|change)\s+(?:the\s+|my\s+|last\s+|latest\s+)?blender\s+(?:model|scene|object)\s*(?:to|with|into)?\s*(.+)$", RegexOptions.IgnoreCase);
        if (bEditEn.Success)
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: "__edit__:" + bEditEn.Groups[1].Value.Trim(), ClearExisting: lower.Contains("render only") || lower.Contains("background"));

        var bEditTe = Regex.Match(raw, @"బ్లెండర్[\u200c\u200d]?(?:లో|లొ)?\s*(?:చివరి\s*)?మోడల్[\u200c\u200d]?(?:ను|ని)?\s+(.+?)\s*(?:మార్చు|ఎడిట్\s*చేయి|ఎడిట్\s*చెయ్)", RegexOptions.IgnoreCase);
        if (bEditTe.Success)
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: "__edit__:" + bEditTe.Groups[1].Value.Trim(), ClearExisting: lower.Contains("రెండర్"));

        // Blender scene/model creation & background rendering (English + Telugu)
        var bRender = Regex.Match(raw, @"^(?:render\s+(.+?)\s+(?:in|with|using)\s+blender|blender\s+render\s+(.+))$", RegexOptions.IgnoreCase);
        if (bRender.Success)
        {
            var prompt = (bRender.Groups[1].Success ? bRender.Groups[1].Value : bRender.Groups[2].Value).Trim();
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: prompt, ClearExisting: true);
        }

        var bTeRender = Regex.Match(raw, @"బ్లెండర్[\u200c\u200d]?(?:లో|లొ)\s+(.+?)\s+రెండర్\s*(?:చేయి|చెయ్|చేయండి)?", RegexOptions.IgnoreCase);
        if (bTeRender.Success)
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: bTeRender.Groups[1].Value.Trim(), ClearExisting: true);

        var bEn1 = Regex.Match(raw, @"(?:open\s+blender\s+(?:and|,)\s+)?(?:create|make|build|design|generate|model)\s+(?:a\s+|an\s+|the\s+)?(.+?)\s+(?:in|with|using)\s+blender\b", RegexOptions.IgnoreCase);
        if (bEn1.Success)
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: bEn1.Groups[1].Value.Trim(), ClearExisting: lower.Contains("render only") || lower.Contains("background"));

        var bEn2 = Regex.Match(raw, @"\bblender\s+(?:create|make|build|design|generate)\s+(.+)$", RegexOptions.IgnoreCase);
        if (bEn2.Success)
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: bEn2.Groups[1].Value.Trim(), ClearExisting: lower.Contains("render only") || lower.Contains("background"));

        var bEn3 = Regex.Match(raw, @"^open\s+blender\s+(?:and\s+|,\s*)?(?:create|make|build|design|generate|model)\s+(.+)$", RegexOptions.IgnoreCase);
        if (bEn3.Success)
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: bEn3.Groups[1].Value.Trim(), ClearExisting: lower.Contains("render only") || lower.Contains("background"));

        var bTe = Regex.Match(raw, @"బ్లెండర్[\u200c\u200d]?(?:లో|లొ)\s+(.+?)\s+(?:మోడల్\s*)?(?:తయారు\s*చేయి|డిజైన్\s*చేయి|క్రియేట్\s*చేయి|చేయి|బిల్డ్\s*చేయి)", RegexOptions.IgnoreCase);
        if (bTe.Success)
            return new ActionProposal(id, ActionType.CreateBlenderScene, generation, Text: bTe.Groups[1].Value.Trim());

        // Unity project/game creation (English + Telugu + chained "open unity and create ...")
        var uEn1 = Regex.Match(raw, @"(?:open\s+unity\s+(?:and|,)\s+)?(?:create|make|build|design|generate)\s+(?:a\s+|an\s+|the\s+)?(.+?)\s+(?:in|with|using)\s+unity\b", RegexOptions.IgnoreCase);
        if (uEn1.Success)
            return new ActionProposal(id, ActionType.CreateUnityProject, generation, Text: uEn1.Groups[1].Value.Trim());

        var uEn2 = Regex.Match(raw, @"^open\s+unity(?:\s+hub)?\s+(?:and\s+|,\s*)?(?:create|make|build|design|generate)\s+(.+)$", RegexOptions.IgnoreCase);
        if (uEn2.Success)
            return new ActionProposal(id, ActionType.CreateUnityProject, generation, Text: uEn2.Groups[1].Value.Trim());

        var uEn3 = Regex.Match(raw, @"\bunity\s+(?:create|make|build|new\s+project|new\s+game)\s+(.+)$", RegexOptions.IgnoreCase);
        if (uEn3.Success)
            return new ActionProposal(id, ActionType.CreateUnityProject, generation, Text: uEn3.Groups[1].Value.Trim());

        var uTe = Regex.Match(raw, @"యూనిటీ[\u200c\u200d]?(?:లో|లొ)\s+(.+?)\s+(?:గేమ్\s*|యాప్\s*|మోడల్\s*|ప్రాజెక్ట్\s*)?(?:తయారు\s*చేయి|డిజైన్\s*చేయి|క్రియేట్\s*చేయి|చేయి|బిల్డ్\s*చేయి)", RegexOptions.IgnoreCase);
        if (uTe.Success)
            return new ActionProposal(id, ActionType.CreateUnityProject, generation, Text: uTe.Groups[1].Value.Trim());

        return null;
    }

    private static ActionProposal? TryParseV16ProductivityCommand(string id, string raw, string lower, long generation)
    {
        // Taskbar / open windows listing (instant, zero API)
        if (Regex.IsMatch(lower, @"^(?:list|show|what)\s+(?:are\s+)?(?:the\s+)?(?:open|running|taskbar)\s+(?:apps?|windows?)$", RegexOptions.IgnoreCase) ||
            lower.Contains("ఓపెన్ యాప్స్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("ఏ యాప్స్ ఓపెన్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "list");

        // Safe interactive Linux basics tutor (read-only lessons — zero arbitrary shell execution!)
        var linuxPractice = Regex.Match(raw, @"^(?:linux\s+practice|practice\s+linux|check\s+linux)\s+(.+)$", RegexOptions.IgnoreCase);
        if (linuxPractice.Success)
            return new ActionProposal(id, ActionType.LinuxLesson, generation, Text: linuxPractice.Groups[1].Value.Trim());

        if (Regex.IsMatch(lower, @"^(?:learn|teach(?:\s+me)?|start|practice|next)\s+(?:kali\s+)?linux(?:\s+(?:commands?|basics?|lesson|guide))?$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(lower, @"^(?:kali\s+linux|linux)\s+(?:guide|tutorial|lesson|commands?|basics?|next)$", RegexOptions.IgnoreCase) ||
            lower.Contains("లైనక్స్ నేర్పు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("లైనక్స్ ప్రాక్టీస్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.LinuxLesson, generation, Text: lower.Contains("next") ? "__NEXT__" : "__START__");

        // Instant browser tab shortcuts (new tab, reopen tab, close tab, close all tabs — zero API call!)
        if (Regex.IsMatch(lower, @"^(?:open\s+(?:a\s+)?)?new\s+tab(?:\s+please)?$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(lower, @"^(?:new\s+tab\s+open\s*chey[iy]?|tab\s+open\s*chey[iy]?)$", RegexOptions.IgnoreCase) ||
            lower.Equals("న్యూ ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("కొత్త ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("న్యూ ట్యాబ్ ఓపెన్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("కొత్త ట్యాబ్ ఓపెన్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("న్యూ ట్యాబ్ తెరువు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("కొత్త ట్యాబ్ తెరువు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("న్యూ ట్యాబ్ తెరవండి", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("కొత్త ట్యాబ్ తెరవండి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ట్యాబ్ ఓపెన్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ట్యాబ్ ఓపెన్ చెయ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ట్యాబ్ ఓపెన్ చెయ్యి", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "ctrl+t");

        if (Regex.IsMatch(lower, @"^reopen\s+(?:the\s+)?(?:last\s+|closed\s+)?tab$", RegexOptions.IgnoreCase) ||
            lower.Contains("పాత ట్యాబ్ తెరువు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("క్లోజ్ చేసిన ట్యాబ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "ctrl+shift+t");

        if (Regex.IsMatch(lower, @"^close\s+all\s+(?:the\s+)?tabs$", RegexOptions.IgnoreCase) ||
            lower.Contains("ట్యాబ్స్ అన్నీ క్లోజ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("అన్ని ట్యాబ్స్ క్లోజ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("అన్ని ట్యాబ్స్ మూసే", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "ctrl+shift+w");

        if (Regex.IsMatch(lower, @"^(?:close\s+(?:this|the|current)?\s*tab|tab\s+close\s*chey[iy]?)$", RegexOptions.IgnoreCase) ||
            lower.Contains("ట్యాబ్ క్లోజ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("ఈ ట్యాబ్ మూసివేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("ఈ ట్యాబ్ క్లోజ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("ట్యాబ్ మూసివేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("ట్యాబ్ మూసివేయండి", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("ట్యాబ్ మూసేయ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("ట్యాబ్ మూసేయి", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PressKey, generation, Target: "ctrl+w");

        // Safe software install / download search (Microsoft Store + official web download + winget hint — NEVER silent install!)
        var searchInstall = Regex.Match(lower, @"^(?:please\s+)?(?:search|find)(?:\s+for)?\s+(?:and\s+)?(?:install|download)\s+(?:the\s+)?(.+?)(?:\s+(?:app|software|program|on\s+windows|in\s+store|from\s+store))?$", RegexOptions.IgnoreCase);
        if (searchInstall.Success)
        {
            var target = searchInstall.Groups[1].Value.Trim().Trim('"', '\'');
            if (!string.IsNullOrWhiteSpace(target) && !target.Contains("3d model", StringComparison.OrdinalIgnoreCase))
                return new ActionProposal(id, ActionType.SearchInstallApp, generation, Target: target);
        }

        var searchAndInstall = Regex.Match(lower, @"^(?:please\s+)?(?:search|find)\s+(?:for\s+)?(.+?)\s+and\s+(?:install|download)(?:\s+it)?(?:\s+(?:on\s+windows|in\s+store|from\s+store))?$", RegexOptions.IgnoreCase);
        if (searchAndInstall.Success)
        {
            var target = searchAndInstall.Groups[1].Value.Trim().Trim('"', '\'');
            if (!string.IsNullOrWhiteSpace(target) && !target.Contains("3d model", StringComparison.OrdinalIgnoreCase))
                return new ActionProposal(id, ActionType.SearchInstallApp, generation, Target: target);
        }

        var enInstall = Regex.Match(lower, @"^(?:please\s+)?(?:install|download|get|setup)\s+(?:the\s+)?(.+?)(?:\s+(?:app|software|program|on\s+windows|in\s+store|from\s+store))?$", RegexOptions.IgnoreCase);
        if (enInstall.Success)
        {
            var target = enInstall.Groups[1].Value.Trim().Trim('"', '\'');
            if (!string.IsNullOrWhiteSpace(target) && !target.Contains("3d model", StringComparison.OrdinalIgnoreCase))
                return new ActionProposal(id, ActionType.SearchInstallApp, generation, Target: target);
        }

        var teInstall = Regex.Match(lower, @"^(.+?)\s+(?:యాప్\s*)?(?:వెతికి\s*)?(?:ఇన్స్టాల్\s*చేయి|ఇన్స్టాల్\s*చెయ్|ఇన్‌స్టాల్\s*చేయి|ఇన్‌స్టాల్\s*చెయ్|ఇన్స్టాల్|డౌన్లోడ్\s*చేయి|డౌన్లోడ్\s*చెయ్|డౌన్‌లోడ్\s*చేయి|డౌన్‌లోడ్\s*చెయ్)$", RegexOptions.IgnoreCase);
        if (teInstall.Success)
        {
            var target = teInstall.Groups[1].Value.Trim().Trim('"', '\'');
            if (!string.IsNullOrWhiteSpace(target) && !target.Contains("మోడల్", StringComparison.OrdinalIgnoreCase))
                return new ActionProposal(id, ActionType.SearchInstallApp, generation, Target: target);
        }

        // Creative shortcuts: YouTube thumbnail maker (quoted title or "generate"/"local" builds crisp 1280x720 PNG locally; bare phrase opens Canva)
        bool hasQuotedThumbTitle = Regex.IsMatch(raw, "[\"“”'][^\"“”']{2,48}[\"“”']");
        if (!lower.Contains("video") && !lower.Contains("వీడియో") &&
            (hasQuotedThumbTitle || lower.Contains("generate thumbnail") || lower.Contains("local thumbnail")) &&
            (Regex.IsMatch(lower, @"\b(?:create|make|build|generate|design)\s+(?:a\s+|an\s+)?(?:youtube\s+|local\s+)?thumbnail\b", RegexOptions.IgnoreCase) ||
             lower.Contains("థంబ్‌నెయిల్ తయారు") || lower.Contains("థంబ్నెయిల్ తయారు")))
            return new ActionProposal(id, ActionType.EditPhoto, generation, Direction: "thumbnail", Text: raw);

        if (Regex.IsMatch(lower, @"\b(?:create|make|design|open)\s+(?:a\s+|youtube\s+)?thumbnail\b", RegexOptions.IgnoreCase) ||
            lower.Contains("థంబ్ నెయిల్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("థంబ్‌నెయిల్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.OpenSite, generation, Target: "Canva Thumbnails", Url: "https://www.canva.com/create/youtube-thumbnails/");

        // V18.0 Skydive-parity local & fast productivity commands (English + Telugu)
        if (Regex.IsMatch(lower, @"^(?:split\s+screen|tile\s+windows|side\s+by\s+side)$", RegexOptions.IgnoreCase) ||
            lower.Contains("స్క్రీన్ స్ప్లిట్") || lower.Contains("స్ప్లిట్ స్క్రీన్"))
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "split_screen");

        if (Regex.IsMatch(lower, @"^(?:snap(?:\s+window)?\s+(?:to\s+)?left|move\s+window\s+left|window\s+left)$", RegexOptions.IgnoreCase) ||
            lower.Contains("ఎడమవైపు స్నాప్") || lower.Contains("లెఫ్ట్ స్నాప్"))
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "snap_left");

        if (Regex.IsMatch(lower, @"^(?:snap(?:\s+window)?\s+(?:to\s+)?right|move\s+window\s+right|window\s+right)$", RegexOptions.IgnoreCase) ||
            lower.Contains("కుడివైపు స్నాప్") || lower.Contains("రైట్ స్నాప్"))
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "snap_right");

        var wpMatch = Regex.Match(raw, @"^(?:change|set|update)\s+(?:desktop\s+)?wallpaper(?:\s+(?:to|with))?\s*(.*)$", RegexOptions.IgnoreCase);
        if (wpMatch.Success)
            return new ActionProposal(id, ActionType.ChangeWallpaper, generation, Text: wpMatch.Groups[1].Value.Trim());
        if (lower.Contains("వాల్‌పేపర్ మార్చు") || lower.Contains("వాల్ పేపర్ మార్చు") || lower.Contains("వాల్‌పేపర్ సెట్") || lower.Contains("వాల్ పేపర్ సెట్"))
            return new ActionProposal(id, ActionType.ChangeWallpaper, generation, Text: raw);

        // IRCTC train search shortcut (stops safely before login / CAPTCHA / UPI payment!)
        if (Regex.IsMatch(lower, @"\b(?:irctc|book\s+(?:a\s+)?train|train\s+tickets?|train\s+search|check\s+trains?)\b", RegexOptions.IgnoreCase) ||
            lower.Contains("రైలు టికెట్") || lower.Contains("ట్రైన్ టికెట్") || lower.Contains("ఐఆర్‌సిటిసి") || lower.Contains("ట్రైన్ బుక్"))
            return new ActionProposal(id, ActionType.OpenSite, generation, Target: "IRCTC", Url: "https://www.irctc.co.in/nget/train-search");

        // Job apply / search assistant (opens LinkedIn/Naukri/Indeed + clipboard summary; pauses before Submit)
        var jobMatch = Regex.Match(raw, @"^(?:auto\s+)?(?:apply|find|search)\s+(?:for\s+)?jobs?(?:\s+(?:for|as|in|on)\s+(.+))?$", RegexOptions.IgnoreCase);
        if (jobMatch.Success)
            return new ActionProposal(id, ActionType.JobAssist, generation, Text: string.IsNullOrWhiteSpace(jobMatch.Groups[1].Value) ? "software developer" : jobMatch.Groups[1].Value.Trim());
        if (lower.Contains("జాబ్ అప్లై") || lower.Contains("ఉద్యోగాలు వెతుకు") || lower.Contains("జాబ్స్ వెతుకు"))
            return new ActionProposal(id, ActionType.JobAssist, generation, Text: raw);

        // Research + comparison table in Notepad & styled HTML
        var resMatch = Regex.Match(raw, @"^(?:research|compare)\s+(.+?)(?:\s+(?:comparison\s+table|table|in\s+notepad|in\s+notes))?$", RegexOptions.IgnoreCase);
        if (resMatch.Success && (lower.Contains("table") || lower.Contains("notepad") || lower.Contains("notes") || lower.Contains(" vs ") || lower.Contains("compare")))
            return new ActionProposal(id, ActionType.ResearchNotes, generation, Text: resMatch.Groups[1].Value.Trim());
        if (lower.Contains("కంపారిజన్ టేబుల్") || (lower.Contains("రీసెర్చ్") && lower.Contains("నోట్")))
            return new ActionProposal(id, ActionType.ResearchNotes, generation, Text: raw);

        // Real-time Telugu <-> English translator
        var trEn = Regex.Match(raw, @"^translate\s+(?:to|into)\s+(telugu|english)\s*:?\s*(.+)$", RegexOptions.IgnoreCase);
        if (trEn.Success)
            return new ActionProposal(id, ActionType.TranslateText, generation, Direction: trEn.Groups[1].Value.ToLowerInvariant(), Text: trEn.Groups[2].Value.Trim());
        var trAuto = Regex.Match(raw, @"^translate\s*:?\s+(.+)$", RegexOptions.IgnoreCase);
        if (trAuto.Success && trAuto.Groups[1].Value.Trim().Length > 1)
            return new ActionProposal(id, ActionType.TranslateText, generation, Direction: "auto", Text: trAuto.Groups[1].Value.Trim());
        var trTe = Regex.Match(raw, @"^(.+?)\s*(?:తెలుగులోకి|ఇంగ్లీష్‌లోకి|ఇంగ్లీషులోకి)\s*(?:అనువదించు|ట్రాన్స్‌లేట్\s*చెయ్|ట్రాన్స్లేట్\s*చెయ్)$", RegexOptions.IgnoreCase);
        if (trTe.Success)
            return new ActionProposal(id, ActionType.TranslateText, generation, Direction: lower.Contains("తెలుగులోకి") ? "telugu" : "english", Text: trTe.Groups[1].Value.Trim());

        // Local Photo Enhance / Background Removal / YouTube Thumbnail Maker (keeps video ops in EditVideo!)
        if (!lower.Contains("video") && !lower.Contains("వీడియో"))
        {
            if (Regex.IsMatch(lower, @"\b(?:remove|erase|delete)\s+(?:the\s+)?(?:photo|image|picture)?\s*background\b|\bno\s+background\b", RegexOptions.IgnoreCase) ||
                lower.Contains("ఫోటో బ్యాక్‌గ్రౌండ్") || lower.Contains("బ్యాక్‌గ్రౌండ్ రిమూవ్") || lower.Contains("బ్యాక్గ్రౌండ్ రిమూవ్"))
                return new ActionProposal(id, ActionType.EditPhoto, generation, Direction: "remove_bg", Text: raw);

            if (Regex.IsMatch(lower, @"\b(?:enhance|upscale|sharpen|improve|fix|brighten)\s+(?:the\s+|my\s+|latest\s+)?(?:photo|image|picture|pic)\b", RegexOptions.IgnoreCase) ||
                lower.Contains("ఫోటో ఎన్‌హాన్స్") || lower.Contains("ఫోటో క్వాలిటీ పెంచు"))
                return new ActionProposal(id, ActionType.EditPhoto, generation, Direction: "enhance", Text: raw);

            if (Regex.IsMatch(lower, @"\b(?:create|make|build|generate|design)\s+(?:a\s+|an\s+)?(?:youtube\s+)?thumbnail\b", RegexOptions.IgnoreCase) ||
                lower.Contains("థంబ్‌నెయిల్ తయారు") || lower.Contains("థంబ్నెయిల్ తయారు"))
                return new ActionProposal(id, ActionType.EditPhoto, generation, Direction: "thumbnail", Text: raw);
        }

        // Local FFmpeg Video Editing Pipeline (V17.4 — trim, 9:16 short, mute, mp3, thumbnail, speed, compress, add audio/voiceover, transition, logo overlay, green-screen bg, text caption)
        if (IsVideoEditCommand(lower))
            return new ActionProposal(id, ActionType.EditVideo, generation, Text: raw);

        // Business Profile -> Responsive HTML/CSS/JS Website Code Generator (V17.4)
        if (IsWebsiteBuildCommand(lower))
            return new ActionProposal(id, ActionType.GenerateWebsite, generation, Text: raw);

        var sfxEn = Regex.Match(lower, @"^(?:find|search|download|get|free)?\s*(?:sound\s+effects?|sfx)\s+(?:for\s+)?(.+)$", RegexOptions.IgnoreCase);
        if (sfxEn.Success)
        {
            var q = Unquote(sfxEn.Groups[1].Value.Trim());
            if (!string.IsNullOrWhiteSpace(q))
                return new ActionProposal(id, ActionType.OpenSite, generation, Target: "Pixabay SFX", Url: $"https://pixabay.com/sound-effects/search/{Uri.EscapeDataString(q)}/");
        }

        var sfxTe = Regex.Match(lower, @"^(.+?)\s+(?:సౌండ్\s*ఎఫెక్ట్|సౌండ్\s*ఎఫెక్ట్స్)(?:\s*(?:వెతుకు|డౌన్లోడ్|ఇవ్వు))?$", RegexOptions.IgnoreCase);
        if (sfxTe.Success)
        {
            var q = Unquote(sfxTe.Groups[1].Value.Trim());
            if (!string.IsNullOrWhiteSpace(q))
                return new ActionProposal(id, ActionType.OpenSite, generation, Target: "Pixabay SFX", Url: $"https://pixabay.com/sound-effects/search/{Uri.EscapeDataString(q)}/");
        }

        // Food delivery search/open shortcuts (Swiggy & Zomato — ALWAYS stops before payment/order placement!)
        var foodEn = Regex.Match(lower, @"^(?:order|search|find|get|browse)\s+(?:for\s+)?(.+?)\s+(?:on|in|from)\s+(swiggy|zomato)$", RegexOptions.IgnoreCase);
        if (foodEn.Success)
        {
            var item = Unquote(foodEn.Groups[1].Value.Trim());
            var svc = foodEn.Groups[2].Value.ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(item))
            {
                var url = svc == "swiggy"
                    ? $"https://www.swiggy.com/search?query={Uri.EscapeDataString(item)}"
                    : $"https://www.zomato.com/search?q={Uri.EscapeDataString(item)}";
                return new ActionProposal(id, ActionType.OpenSite, generation, Target: svc == "swiggy" ? "Swiggy" : "Zomato", Url: url);
            }
        }

        var foodTe = Regex.Match(lower, @"^(swiggy|zomato|స్విగ్గీ|జొమాటో|జోమాటో)[\u200c\u200d]?(?:లో|lo)\s+(.+?)\s+(?:ఆర్డర్\s*చేయి|ఆర్డర్\s*చెయ్|ఆర్డర్|సెర్చ్\s*చేయి|సెర్చ్\s*చెయ్|వెతుకు|చూడు|order\s*chey[iy]?|search\s*chey[iy]?)$", RegexOptions.IgnoreCase);
        if (foodTe.Success)
        {
            var svcRaw = foodTe.Groups[1].Value.ToLowerInvariant();
            var item = Unquote(foodTe.Groups[2].Value.Trim());
            bool isSwiggy = svcRaw is "swiggy" or "స్విగ్గీ";
            if (!string.IsNullOrWhiteSpace(item))
            {
                var url = isSwiggy
                    ? $"https://www.swiggy.com/search?query={Uri.EscapeDataString(item)}"
                    : $"https://www.zomato.com/search?q={Uri.EscapeDataString(item)}";
                return new ActionProposal(id, ActionType.OpenSite, generation, Target: isSwiggy ? "Swiggy" : "Zomato", Url: url);
            }
        }

        // WhatsApp Web safe draft-only trigger (never silently sends!)
        if (Regex.IsMatch(lower, @"^(?:open\s+)?whatsapp\s+web$", RegexOptions.IgnoreCase) ||
            lower.Contains("వాట్సాప్ వెబ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.OpenSite, generation, Target: "WhatsApp Web", Url: "https://web.whatsapp.com");

        return null;
    }

    public static bool IsLikelyMultiStepGoal(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim();
        // Exclude explicit email/dictation/typing commands from multi-step agent splitting
        if (Regex.IsMatch(s, @"^(?:type|టైప్|change\s+(?:the\s+)?text|replace\s+text|draft|compose|write\s+(?:an?\s+)?email)\b", RegexOptions.IgnoreCase))
            return false;
        if (Regex.IsMatch(s, @"\b(and\s+then|after\s+that|then\s+(?:open|click|search|type|save|scroll|close|play|explain|summarize))\b", RegexOptions.IgnoreCase))
            return true;
        if (Regex.IsMatch(s, @"\bopen\s+.+?\s*,\s*(?:search|click|go\s+to|navigate|type|scroll|play|open|read|summarize|explain)\b", RegexOptions.IgnoreCase))
            return true;
        if (Regex.IsMatch(s, @"\bopen\s+.+?\s+and\s+(?:search|click|type|scroll|play|open|read|summarize|explain|like|subscribe|save)\b", RegexOptions.IgnoreCase))
            return true;
        if (s.Contains("ఓపెన్ చేసి", StringComparison.OrdinalIgnoreCase) &&
            (s.Contains("సెర్చ్", StringComparison.OrdinalIgnoreCase) || s.Contains("క్లిక్", StringComparison.OrdinalIgnoreCase) ||
             s.Contains("టైప్", StringComparison.OrdinalIgnoreCase) || s.Contains("ప్లే", StringComparison.OrdinalIgnoreCase) ||
             s.Contains("సేవ్", StringComparison.OrdinalIgnoreCase) || s.Contains("చదువు", StringComparison.OrdinalIgnoreCase) ||
             s.Contains("వివరించు", StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private static bool IsVideoEditCommand(string lower)
    {
        if (lower.Contains("youtube", StringComparison.OrdinalIgnoreCase) || lower.Contains("యూట్యూబ్", StringComparison.OrdinalIgnoreCase))
            return false;
        if (lower.Contains("video", StringComparison.OrdinalIgnoreCase) || lower.Contains("వీడియో", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("clip", StringComparison.OrdinalIgnoreCase) || lower.Contains("short", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("reel", StringComparison.OrdinalIgnoreCase) || lower.Contains("రీల్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("షార్ట్", StringComparison.OrdinalIgnoreCase))
        {
            if (Regex.IsMatch(lower, @"\b(trim|cut|mute|remove\s+audio|strip\s+audio|extract\s+audio|to\s+mp3|compress|reduce\s+size|speed\s*up|slow\s*mo|slow\s+motion|vertical|9:16|add\s+(?:music|audio|bgm|sfx|sound|voiceover|logo|watermark|text|caption|transition|fade)|replace\s+background|remove\s+background|green\s+screen|save\s+thumbnail|extract\s+thumbnail|edit\s+video|fade\s+in|fade\s+out|transition|rough\s*cut|remove\s+silence|cut\s+silence|remove\s+pauses?|sync\s+audio|audio\s+sync|normalize\s+audio|loudness)\b", RegexOptions.IgnoreCase))
                return true;
            if (lower.Contains("కట్") || lower.Contains("ట్రిమ్") || lower.Contains("మ్యూట్") ||
                lower.Contains("ఆడియో తీసే") || lower.Contains("ఆడియో ఎక్స్") || lower.Contains("కంప్రెస్") ||
                lower.Contains("స్పీడ్") || lower.Contains("స్లో మోషన్") || lower.Contains("ట్రాన్సిషన్") ||
                lower.Contains("లోగో") || lower.Contains("వాయిస్ ఓవర్") || lower.Contains("బ్యాక్‌గ్రౌండ్") ||
                lower.Contains("బ్యాక్గ్రౌండ్") || lower.Contains("ఎడిట్") || lower.Contains("మ్యూజిక్ యాడ్") ||
                lower.Contains("సౌండ్ ఎఫెక్ట్ యాడ్") || lower.Contains("షార్ట్ గా మార్చు") || lower.Contains("రీల్ గా మార్చు") ||
                lower.Contains("రఫ్ కట్") || lower.Contains("సైలెన్స్") || lower.Contains("ఆడియో సింక్"))
                return true;
        }
        return false;
    }

    private static bool IsWebsiteBuildCommand(string lower)
    {
        if (Regex.IsMatch(lower, @"\b(?:create|build|make|design|generate|code|write)\s+(?:a\s+|an\s+|the\s+|my\s+)?(?:responsive\s+|modern\s+|business\s+|landing\s+|portfolio\s+|agency\s+|restaurant\s+|clinic\s+|store\s+|personal\s+)*(?:website|web\s*site|landing\s*page|business\s+site|portfolio\s+site)\b", RegexOptions.IgnoreCase))
            return true;
        if ((lower.Contains("వెబ్‌సైట్") || lower.Contains("వెబ్సైట్") || lower.Contains("వెబ్ సైట్")) &&
            (lower.Contains("తయారు") || lower.Contains("క్రియేట్") || lower.Contains("కోడ్") || lower.Contains("డిజైన్") || lower.Contains("చేయి") || lower.Contains("చెయ్")))
            return true;
        return false;
    }

    private static ActionProposal? TryParseWindowAction(string id, string lower, long generation)
    {
        var enClose = Regex.Match(lower, @"^close\s+(?:the\s+|this\s+)?(.+)$", RegexOptions.IgnoreCase);
        if (enClose.Success)
        {
            var t = enClose.Groups[1].Value.Trim();
            if (t is "tab" or "this tab" or "current tab")
                return new ActionProposal(id, ActionType.PressKey, generation, Target: "ctrl+w");
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "close",
                Target: t is "window" or "app" ? null : NormalizeAppAlias(t));
        }
        var enMin = Regex.Match(lower, @"^minimize(?:\s+(?:the\s+|this\s+)?(.+))?$", RegexOptions.IgnoreCase);
        if (enMin.Success)
        {
            var t = enMin.Groups[1].Value.Trim();
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "minimize",
                Target: string.IsNullOrEmpty(t) || t is "window" or "app" ? null : NormalizeAppAlias(t));
        }
        var enMax = Regex.Match(lower, @"^maximize(?:\s+(?:the\s+|this\s+)?(.+))?$", RegexOptions.IgnoreCase);
        if (enMax.Success)
        {
            var t = enMax.Groups[1].Value.Trim();
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "maximize",
                Target: string.IsNullOrEmpty(t) || t is "window" or "app" ? null : NormalizeAppAlias(t));
        }
        var enRes = Regex.Match(lower, @"^restore(?:\s+(?:the\s+|this\s+)?(.+))?$", RegexOptions.IgnoreCase);
        if (enRes.Success)
        {
            var t = enRes.Groups[1].Value.Trim();
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "restore",
                Target: string.IsNullOrEmpty(t) || t is "window" or "app" ? null : NormalizeAppAlias(t));
        }
        var teClose = Regex.Match(lower, @"^(.+?)\s+(?:క్లోజ్\s*చేయి|క్లోజ్\s*చెయ్|క్లోజ్\s*చేయండి|మూసివేయి|మూసేయ్|మూయ్)$", RegexOptions.IgnoreCase);
        if (teClose.Success)
        {
            var t = teClose.Groups[1].Value.Trim();
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "close",
                Target: NormalizeAppAlias(t));
        }
        if (lower.Contains("మినిమైజ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "minimize");
        if (lower.Contains("మాక్సిమైజ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.WindowAction, generation, Direction: "maximize");
        return null;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"'))
            return value[1..^1];
        return value;
    }

    private static ActionProposal? TryParseSystemVolume(string id, string lower, long generation)
    {
        var setMatch = Regex.Match(lower, @"(?:set\s+volume\s+(?:to\s+)?|volume\s+)(\d{1,3})\s*(?:%|percent)?", RegexOptions.IgnoreCase);
        if (setMatch.Success)
            return new ActionProposal(id, ActionType.SystemVolume, generation, Direction: "set", Amount: Math.Clamp(int.Parse(setMatch.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100));

        var teSetMatch = Regex.Match(lower, @"(?:వాల్యూమ్|సౌండ్)\s*(\d{1,3})\s*(?:%|పెట్టు|చెయ్యి|చేయి)", RegexOptions.IgnoreCase);
        if (teSetMatch.Success)
            return new ActionProposal(id, ActionType.SystemVolume, generation, Direction: "set", Amount: Math.Clamp(int.Parse(teSetMatch.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100));

        if (lower.Contains("unmute", StringComparison.OrdinalIgnoreCase) || lower.Contains("అన్మ్యూట్", StringComparison.OrdinalIgnoreCase) || lower.Contains("అన్ మ్యూట్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SystemVolume, generation, Direction: "unmute", Amount: 0);

        if (lower.Contains("mute", StringComparison.OrdinalIgnoreCase) || lower.Contains("మ్యూట్", StringComparison.OrdinalIgnoreCase) || lower.Equals("సౌండ్ ఆపు", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SystemVolume, generation, Direction: "mute", Amount: 0);

        if (Regex.IsMatch(lower, @"\b(volume\s+up|increase\s+(?:the\s+)?volume|raise\s+(?:the\s+)?volume|turn\s+(?:it\s+|the\s+volume\s+)?up|louder|sound\s+up)\b", RegexOptions.IgnoreCase) ||
            lower.Contains("వాల్యూమ్ పెంచు", StringComparison.OrdinalIgnoreCase) || lower.Contains("వాల్యూమ్ ఇంక్రీస్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("సౌండ్ పెంచు", StringComparison.OrdinalIgnoreCase) || lower.Contains("సౌండ్ ఎక్కువ", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SystemVolume, generation, Direction: "up", Amount: 15);

        if (Regex.IsMatch(lower, @"\b(volume\s+down|decrease\s+(?:the\s+)?volume|lower\s+(?:the\s+)?volume|turn\s+(?:it\s+|the\s+volume\s+)?down|quieter|sound\s+down)\b", RegexOptions.IgnoreCase) ||
            lower.Contains("వాల్యూమ్ తగ్గించు", StringComparison.OrdinalIgnoreCase) || lower.Contains("వాల్యూమ్ డిక్రీస్", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("సౌండ్ తగ్గించు", StringComparison.OrdinalIgnoreCase) || lower.Contains("సౌండ్ తక్కువ", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SystemVolume, generation, Direction: "down", Amount: 15);

        if (Regex.IsMatch(lower, @"\b(max\s+volume|full\s+volume)\b", RegexOptions.IgnoreCase) || lower.Contains("ఫుల్ సౌండ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SystemVolume, generation, Direction: "set", Amount: 100);

        return null;
    }

    private static ActionProposal? TryParseSystemBrightness(string id, string lower, long generation)
    {
        var setMatch = Regex.Match(lower, @"(?:set\s+brightness\s+(?:to\s+)?|brightness\s+)(\d{1,3})\s*(?:%|percent)?", RegexOptions.IgnoreCase);
        if (setMatch.Success)
            return new ActionProposal(id, ActionType.SystemBrightness, generation, Direction: "set", Amount: Math.Clamp(int.Parse(setMatch.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100));

        var teSet = Regex.Match(lower, @"బ్రైట్[\u200c\u200d]?నెస్\s*(\d{1,3})\s*(?:%|పెట్టు|చెయ్యి|చేయి)", RegexOptions.IgnoreCase);
        if (teSet.Success)
            return new ActionProposal(id, ActionType.SystemBrightness, generation, Direction: "set", Amount: Math.Clamp(int.Parse(teSet.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100));

        if (Regex.IsMatch(lower, @"\b(brightness\s+up|increase\s+(?:the\s+)?brightness|raise\s+(?:the\s+)?brightness|brighter)\b", RegexOptions.IgnoreCase) ||
            lower.Contains("బ్రైట్‌నెస్ పెంచు", StringComparison.OrdinalIgnoreCase) || lower.Contains("బ్రైట్నెస్ పెంచు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("బ్రైట్నెస్ ఇంక్రీస్", StringComparison.OrdinalIgnoreCase) || lower.Contains("బ్రైట్‌నెస్ ఇంక్రీస్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SystemBrightness, generation, Direction: "up", Amount: 15);

        if (Regex.IsMatch(lower, @"\b(brightness\s+down|decrease\s+(?:the\s+)?brightness|lower\s+(?:the\s+)?brightness|dimmer|dim\s+(?:the\s+)?screen)\b", RegexOptions.IgnoreCase) ||
            lower.Contains("బ్రైట్‌నెస్ తగ్గించు", StringComparison.OrdinalIgnoreCase) || lower.Contains("బ్రైట్నెస్ తగ్గించు", StringComparison.OrdinalIgnoreCase) ||
            lower.Contains("బ్రైట్నెస్ డిక్రీస్", StringComparison.OrdinalIgnoreCase) || lower.Contains("బ్రైట్‌నెస్ డిక్రీస్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SystemBrightness, generation, Direction: "down", Amount: 15);

        if (Regex.IsMatch(lower, @"\b(max\s+brightness|full\s+brightness)\b", RegexOptions.IgnoreCase))
            return new ActionProposal(id, ActionType.SystemBrightness, generation, Direction: "set", Amount: 100);

        return null;
    }

    private static ActionProposal? TryParseTabSwitch(string id, string lower, long generation)
    {
        if (Regex.IsMatch(lower, @"^(?:switch\s+to\s+|go\s+to\s+|open\s+)?(?:the\s+)?next\s+tab$", RegexOptions.IgnoreCase) ||
            lower.Equals("పక్క ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("పక్క ట్యాబ్ కి వెళ్ళు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("తర్వాత ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("తరువాత ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("నెక్స్ట్ ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ట్యాబ్ మార్చు", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SwitchTab, generation, Direction: "next");

        if (Regex.IsMatch(lower, @"^(?:switch\s+to\s+|go\s+to\s+|open\s+)?(?:the\s+)?(?:previous|prev|back)\s+tab$", RegexOptions.IgnoreCase) ||
            lower.Equals("ముందు ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ముందు ట్యాబ్ కి వెళ్ళు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ప్రీవియస్ ట్యాబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("పాత ట్యాబ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.SwitchTab, generation, Direction: "prev");

        var idxMatch = Regex.Match(lower, @"^(?:switch\s+to\s+|go\s+to\s+|open\s+)?tab\s+(\d)$", RegexOptions.IgnoreCase);
        if (idxMatch.Success && int.TryParse(idxMatch.Groups[1].Value, out int tabNum) && tabNum is >= 1 and <= 9)
            return new ActionProposal(id, ActionType.SwitchTab, generation, Direction: "index", Amount: tabNum);

        var tabOrdinals = new (string Pattern, int Index)[]
        {
            (@"\b(first|1st)\b|మొదటి|ఫస్ట్", 1),
            (@"\b(second|2nd)\b|రెండో|రెండవ|సెకండ్", 2),
            (@"\b(third|3rd)\b|మూడో|మూడవ|థర్డ్", 3),
            (@"\b(fourth|4th)\b|నాలుగో|నాలుగవ|ఫోర్త్", 4),
            (@"\b(fifth|5th)\b|ఐదో|ఐదవ|ఫిఫ్త్", 5),
            (@"\b(sixth|6th)\b|ఆరో|ఆరవ|సిక్స్త్", 6),
            (@"\b(seventh|7th)\b|ఏడో|ఏడవ", 7),
            (@"\b(eighth|8th)\b|ఎనిమిదో|ఎనిమిదవ", 8),
            (@"\b(ninth|9th)\b|తొమ్మిదో|తొమ్మిదవ", 9)
        };
        if (lower.Contains("tab", StringComparison.OrdinalIgnoreCase) || lower.Contains("ట్యాబ్", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (pat, idx) in tabOrdinals)
            {
                if (Regex.IsMatch(lower, pat, RegexOptions.IgnoreCase))
                    return new ActionProposal(id, ActionType.SwitchTab, generation, Direction: "index", Amount: idx);
            }
        }

        var namedEn = Regex.Match(lower, @"^(?:switch\s+to|go\s+to|click)\s+(?:the\s+)?(.+?)\s+tab$", RegexOptions.IgnoreCase);
        if (namedEn.Success)
        {
            var nm = namedEn.Groups[1].Value.Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(nm))
                return new ActionProposal(id, ActionType.SwitchTab, generation, Direction: "name", Target: NormalizeTabAlias(nm));
        }

        var namedTe = Regex.Match(lower, @"^(.+?)\s+ట్యాబ్(?:\s*(?:ఓపెన్\s*చేయి|కి\s*వెళ్ళు|మార్చు|క్లిక్\s*చేయి|క్లిక్))?$", RegexOptions.IgnoreCase);
        if (namedTe.Success)
        {
            var nm = namedTe.Groups[1].Value.Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(nm) &&
                nm is not ("కొత్త" or "న్యూ" or "ఈ" or "పాత" or "అన్ని" or "క్లోజ్" or "మూసే" or "ఓపెన్" or "తెరువు" or "పక్క" or "ముందు"))
                return new ActionProposal(id, ActionType.SwitchTab, generation, Direction: "name", Target: NormalizeTabAlias(nm));
        }

        return null;
    }

    private static string NormalizeTabAlias(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "యూట్యూబ్" or "యూట్యూబ్\u200c" => "YouTube",
        "జిమెయిల్" => "Gmail",
        "గూగుల్" => "Google",
        "కాన్వా" => "Canva",
        "ఫోటోపీ" => "Photopea",
        _ => raw.Trim()
    };

    private static ActionProposal? TryParseYouTubeButton(string id, string lower, long generation)
    {
        if (Regex.IsMatch(lower, @"^(?:click\s+)?(?:the\s+)?like(?:\s+(?:this\s+|the\s+)?video|\s+button)?$", RegexOptions.IgnoreCase) ||
            lower.Equals("లైక్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("లైక్ కొట్టు", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("వీడియో లైక్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("లైక్ బటన్ క్లిక్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ఈ వీడియోని లైక్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("లైక్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.ClickScreenTarget, generation, Target: "YouTube Like button");

        if (Regex.IsMatch(lower, @"^(?:click\s+)?(?:the\s+)?dislike(?:\s+(?:this\s+|the\s+)?video|\s+button)?$", RegexOptions.IgnoreCase) ||
            lower.Equals("డిస్లైక్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("డిస్‌లైక్ చేయి", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.ClickScreenTarget, generation, Target: "YouTube Dislike button");

        if (Regex.IsMatch(lower, @"^(?:click\s+)?(?:the\s+)?subscribe(?:\s+(?:to\s+)?(?:this\s+|the\s+)?channel|\s+button)?$", RegexOptions.IgnoreCase) ||
            lower.Equals("సబ్స్క్రైబ్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("సబ్‌స్క్రైబ్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ఛానెల్ సబ్స్క్రైబ్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("సబ్స్క్రైబ్ బటన్ క్లిక్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("సబ్స్క్రైబ్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("సబ్‌స్క్రైబ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.ClickScreenTarget, generation, Target: "YouTube Subscribe button");

        if (Regex.IsMatch(lower, @"^(?:click\s+)?(?:the\s+)?share(?:\s+(?:this\s+|the\s+)?video|\s+button)?$", RegexOptions.IgnoreCase) ||
            lower.Equals("షేర్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("వీడియో షేర్ చేయి", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.ClickScreenTarget, generation, Target: "YouTube Share button");

        if (Regex.IsMatch(lower, @"^(?:click\s+)?(?:the\s+)?skip\s+ad(?:\s+button)?$", RegexOptions.IgnoreCase) ||
            lower.Equals("యాడ్ స్కిప్ చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("స్కిప్ యాడ్", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.ClickScreenTarget, generation, Target: "Skip Ad button");

        if (Regex.IsMatch(lower, @"^(?:click\s+)?(?:the\s+)?(?:full\s*screen|maximize\s+video)(?:\s+button)?$", RegexOptions.IgnoreCase) ||
            lower.Equals("ఫుల్ స్క్రీన్", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("ఫుల్ స్క్రీన్ పెట్టు", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.ClickScreenTarget, generation, Target: "Full screen button");

        return null;
    }

    private static ActionProposal? TryParseYouTubeSearch(string id, string lower, long generation)
    {
        // English: "search youtube for X", "search X on youtube", "change search to X", "search for X"
        var m1 = Regex.Match(lower, @"^search\s+youtube\s+for\s+(.+)$", RegexOptions.IgnoreCase);
        if (m1.Success) return new ActionProposal(id, ActionType.SearchYouTube, generation, Text: Unquote(m1.Groups[1].Value.Trim()), ClearExisting: true, PressEnter: true);

        var m2 = Regex.Match(lower, @"^search\s+(?:for\s+)?(.+?)\s+(?:on|in)\s+youtube$", RegexOptions.IgnoreCase);
        if (m2.Success) return new ActionProposal(id, ActionType.SearchYouTube, generation, Text: Unquote(m2.Groups[1].Value.Trim()), ClearExisting: true, PressEnter: true);

        var m3 = Regex.Match(lower, @"^(?:change|update|replace)\s+(?:the\s+)?search(?:\s+text)?\s+(?:to|with)\s+(.+)$", RegexOptions.IgnoreCase);
        if (m3.Success) return new ActionProposal(id, ActionType.SearchYouTube, generation, Text: Unquote(m3.Groups[1].Value.Trim()), ClearExisting: true, PressEnter: true);

        var m4 = Regex.Match(lower, @"^youtube\s+(?:lo|లో)\s+(.+?)\s+(?:search\s*chey[iy]?|type\s*chey[iy]?|సెర్చ్\s*చేయి|సెర్చ్|టైప్\s*చేయి)$", RegexOptions.IgnoreCase);
        if (m4.Success) return new ActionProposal(id, ActionType.SearchYouTube, generation, Text: Unquote(m4.Groups[1].Value.Trim()), ClearExisting: true, PressEnter: true);

        var m5 = Regex.Match(lower, @"^యూట్యూబ్[\u200c\u200d]?(?:లో)?\s+(.+?)\s+(?:సెర్చ్\s*చేయి|సెర్చ్\s*చేయండి|సెర్చ్|టైప్\s*చేయి|వెతుకు)$", RegexOptions.IgnoreCase);
        if (m5.Success) return new ActionProposal(id, ActionType.SearchYouTube, generation, Text: Unquote(m5.Groups[1].Value.Trim()), ClearExisting: true, PressEnter: true);

        var m6 = Regex.Match(lower, @"^సెర్చ్\s*(?:బార్\s*లో)?\s+(.+?)\s+(?:టైప్\s*చేయి|సెర్చ్\s*చేయి|మార్చు|పెట్టు)$", RegexOptions.IgnoreCase);
        if (m6.Success) return new ActionProposal(id, ActionType.SearchYouTube, generation, Text: Unquote(m6.Groups[1].Value.Trim()), ClearExisting: true, PressEnter: true);

        var m7 = Regex.Match(lower, @"^(?:type|search)\s+(.+?)\s+(?:in|into|on)\s+(?:the\s+)?(?:youtube\s+)?search(?:\s+bar|\s+box)?$", RegexOptions.IgnoreCase);
        if (m7.Success) return new ActionProposal(id, ActionType.SearchYouTube, generation, Text: Unquote(m7.Groups[1].Value.Trim()), ClearExisting: true, PressEnter: true);

        return null;
    }

    private static ActionProposal? TryParsePlayVideo(string id, string lower, long generation)
    {
        // Ordinals in English & Telugu ("play first video", "play 5th video", "ఐదో వీడియో ప్లే చేయి", "ఫిఫ్త్ వీడియో ప్లే చేయి")
        var ordMap = new (string Pattern, string Label)[]
        {
            (@"\b(first|1st|one)\b|మొదటి|ఫస్ట్", "the 1st video result on screen (reading left-to-right, top-to-bottom)"),
            (@"\b(second|2nd|two)\b|రెండో|రెండవ|సెకండ్", "the 2nd video result on screen (reading left-to-right, top-to-bottom)"),
            (@"\b(third|3rd|three)\b|మూడో|మూడవ|థర్డ్", "the 3rd video result on screen (reading left-to-right, top-to-bottom)"),
            (@"\b(fourth|4th|four)\b|నాలుగో|నాలుగవ|ఫోర్త్", "the 4th video result on screen (reading left-to-right, top-to-bottom)"),
            (@"\b(fifth|5th|five)\b|ఐదో|ఐదవ|ఫిఫ్త్", "the 5th video result on screen (reading left-to-right, top-to-bottom)"),
            (@"\b(sixth|6th|six)\b|ఆరో|ఆరవ|సిక్స్త్", "the 6th video result on screen (reading left-to-right, top-to-bottom)")
        };

        if (lower.Contains("video", StringComparison.OrdinalIgnoreCase) || lower.Contains("వీడియో", StringComparison.OrdinalIgnoreCase))
        {
            if (lower.Contains("play", StringComparison.OrdinalIgnoreCase) || lower.Contains("ప్లే", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (pat, label) in ordMap)
                {
                    if (Regex.IsMatch(lower, pat, RegexOptions.IgnoreCase))
                        return new ActionProposal(id, ActionType.PlayYouTubeVideo, generation, Target: label);
                }
            }
        }

        if (lower.Equals("వీడియో ప్లే చేయి", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("play video", StringComparison.OrdinalIgnoreCase) ||
            lower.Equals("play the video", StringComparison.OrdinalIgnoreCase))
            return new ActionProposal(id, ActionType.PlayYouTubeVideo, generation, Target: "the 1st video result on screen (reading left-to-right, top-to-bottom)");

        var p1 = Regex.Match(lower, @"^play\s+(?:the\s+)?video\s+(.+)$", RegexOptions.IgnoreCase);
        if (p1.Success) return new ActionProposal(id, ActionType.PlayYouTubeVideo, generation, Target: Unquote(p1.Groups[1].Value.Trim()));

        var p2 = Regex.Match(lower, @"^play\s+(.+?)\s+(?:on\s+youtube|video)$", RegexOptions.IgnoreCase);
        if (p2.Success) return new ActionProposal(id, ActionType.PlayYouTubeVideo, generation, Target: Unquote(p2.Groups[1].Value.Trim()));

        var p3 = Regex.Match(lower, @"^(.+?)\s+(?:వీడియో\s*ప్లే\s*చేయి|వీడియో\s*ప్లే\s*చెయ్|వీడియో\s*పెట్టు|ప్లే\s*చేయి|ప్లే\s*చెయ్)$", RegexOptions.IgnoreCase);
        if (p3.Success) return new ActionProposal(id, ActionType.PlayYouTubeVideo, generation, Target: Unquote(p3.Groups[1].Value.Trim()));

        return null;
    }

    /// <summary>
    /// Normalizes common spoken email forms (e.g. "v krishna 9299 at gmail dot com" -> "vkrishna9299@gmail.com").
    /// Always shown in the review card for explicit user verification before sending!
    /// </summary>
    public static string NormalizeSpokenEmail(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim().ToLowerInvariant();
        if (s.Contains('@') && !s.Contains(' ')) return s.TrimEnd('.', ',', ';');

        s = Regex.Replace(s, @"\s+(?:at\s+the\s+rate\s+of|at\s+the\s+rate|at|యాట్)\s+", "@", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+(?:dot|డాట్)\s+", ".", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\b(gmail|yahoo|outlook|hotmail)\s+com\b", "$1.com", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+", "");
        s = s.TrimEnd('.', ',', ';');
        // Handle bare "vkrishna9299gmail.com"
        s = Regex.Replace(s, @"^([a-z0-9._-]+)(gmail\.com|yahoo\.com|outlook\.com|hotmail\.com)$", "$1@$2", RegexOptions.IgnoreCase);
        if (Regex.IsMatch(s, @"^[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}$", RegexOptions.IgnoreCase))
            return s;
        return raw.Trim();
    }

    private static ActionProposal ResolveOpenTarget(string id, string target, long generation)
    {
        var clean = target.Trim().Trim('"', '\'');
        if (KnownSites.TryGetValue(clean, out var siteUrl))
            return new ActionProposal(id, ActionType.OpenSite, generation, Target: clean, Url: siteUrl);

        if (Uri.TryCreate(clean, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            return new ActionProposal(id, ActionType.OpenSite, generation, Target: uri.Host, Url: uri.ToString());

        // Bare domain check like "example.com"
        if (Regex.IsMatch(clean, @"^[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)+(/.*)?$") && !clean.Contains(' '))
        {
            var https = "https://" + clean;
            if (Uri.TryCreate(https, UriKind.Absolute, out var domainUri) && domainUri.Scheme == Uri.UriSchemeHttps)
                return new ActionProposal(id, ActionType.OpenSite, generation, Target: domainUri.Host, Url: domainUri.ToString());
        }

        return new ActionProposal(id, ActionType.OpenApp, generation, Target: NormalizeAppAlias(clean));
    }

    private static string NormalizePhrase(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var trimmed = s.Trim();
        // Keep Unicode letters/marks (crucial for Telugu combining characters!), numbers, spaces
        var chars = trimmed.Where(ch =>
            char.IsLetterOrDigit(ch) ||
            char.GetUnicodeCategory(ch) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark ||
            char.IsWhiteSpace(ch)).ToArray();
        return Regex.Replace(new string(chars), @"\s+", " ").Trim().ToLowerInvariant();
    }
}
