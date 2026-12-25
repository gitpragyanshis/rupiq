using System.Globalization;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

// Financial values are inserted locally. The voice and the visible reply use the same sentence.
internal sealed record ConversationStyle(
    string ThisMonth, string LastMonth, string Spent, string Biggest, string Empty,
    string Breakdown, string More, string Less, string Same, string Greeting, string Clarification)
{
    private static readonly Dictionary<string, ConversationStyle> Styles = new()
    {
        ["od-IN"] = new("ଏ ମାସରେ ଏଯାଏଁ", "ଗତ ମାସରେ",
            "{0} ଆପଣଙ୍କର {1} ଖର୍ଚ୍ଚ ହେଇଛି।", "{0} ସବୁଠୁ ବେଶି ଖର୍ଚ୍ଚ ହେଇଛି {1}ରେ, {2}।",
            "{0} ସେମିତି କିଛି ଖର୍ଚ୍ଚ ମିଳିଲାନି।", "{0} ଖର୍ଚ୍ଚ ଏମିତି ହେଇଛି।",
            "ଆଗ ଅପେକ୍ଷା {0} ଅଧିକ।", "ଆଗ ଅପେକ୍ଷା {0} କମ୍।", "ଦୁଇଥର ଯାକ ସମାନ ଖର୍ଚ୍ଚ ହେଇଛି।",
            "କୁହନ୍ତୁ, କେଉଁ ଖର୍ଚ୍ଚ ବିଷୟରେ ଜାଣିବାକୁ ଚାହୁଁଛନ୍ତି?", "କେଉଁ ମାସର ଖର୍ଚ୍ଚ ଦେଖିବା?"),
        ["en-IN"] = new("So far this month", "Last month",
            "{0}, you spent {1}.", "{0}, your biggest purchase was at {1} for {2}.",
            "{0}, I couldn’t find any matching expenses.", "{0}, here’s where your money went.",
            "That’s {0} more.", "That’s {0} less.", "You spent the same amount both times.",
            "Hi! What would you like to know about your spending?", "Which month or expense should we look at?"),
        ["hi-IN"] = new("इस महीने अब तक", "पिछले महीने",
            "{0} आपने {1} खर्च किए हैं।", "{0} आपका सबसे बड़ा खर्च {1} पर था, {2}।",
            "{0} ऐसा कोई खर्च नहीं मिला।", "{0} आपने कहाँ कितना खर्च किया, देखिए।",
            "यानी पहले से {0} ज़्यादा।", "यानी पहले से {0} कम।", "दोनों बार उतना ही खर्च हुआ।",
            "हेलो! बताइए, किस खर्च के बारे में जानना है?", "किस महीने का खर्च देखें?"),
        ["bn-IN"] = new("এ মাসে এখনও পর্যন্ত", "গত মাসে",
            "{0} আপনার {1} খরচ হয়েছে।", "{0} সবচেয়ে বেশি খরচ হয়েছে {1}-এ, {2}।",
            "{0} এমন কোনও খরচ পেলাম না।", "{0} কোথায় কত খরচ হয়েছে দেখুন।",
            "আগের চেয়ে {0} বেশি।", "আগের চেয়ে {0} কম।", "দুবারই একই খরচ হয়েছে।",
            "বলুন, কোন খরচটা নিয়ে জানতে চান?", "কোন মাসের খরচ দেখব?"),
        ["gu-IN"] = new("આ મહિને અત્યાર સુધીમાં", "ગયા મહિને",
            "{0} તમે {1} ખર્ચ્યા છે.", "{0} સૌથી વધુ ખર્ચ {1}માં થયો, {2}.",
            "{0} આવો કોઈ ખર્ચ મળ્યો નથી.", "{0} ક્યાં કેટલો ખર્ચ થયો એ જુઓ.",
            "પહેલાં કરતાં {0} વધારે.", "પહેલાં કરતાં {0} ઓછા.", "બંને વખતે સરખો ખર્ચ થયો.",
            "કહો, કયા ખર્ચ વિશે જાણવું છે?", "કયા મહિનાનો ખર્ચ જોઈએ?"),
        ["kn-IN"] = new("ಈ ತಿಂಗಳು ಇಲ್ಲಿವರೆಗೆ", "ಕಳೆದ ತಿಂಗಳು",
            "{0} ನೀವು {1} ಖರ್ಚು ಮಾಡಿದ್ದೀರಿ.", "{0} ಅತಿ ಹೆಚ್ಚು ಖರ್ಚಾಗಿದ್ದು {1}ನಲ್ಲಿ, {2}.",
            "{0} ಅಂಥ ಖರ್ಚು ಕಾಣಿಸುತ್ತಿಲ್ಲ.", "{0} ಎಲ್ಲೆಲ್ಲಿ ಎಷ್ಟು ಖರ್ಚಾಗಿದೆ ನೋಡಿ.",
            "ಮೊದಲಿಗಿಂತ {0} ಹೆಚ್ಚು.", "ಮೊದಲಿಗಿಂತ {0} ಕಡಿಮೆ.", "ಎರಡೂ ಸಲ ಒಂದೇ ಖರ್ಚಾಗಿದೆ.",
            "ಹೇಳಿ, ಯಾವ ಖರ್ಚಿನ ಬಗ್ಗೆ ತಿಳಿದುಕೊಳ್ಳಬೇಕು?", "ಯಾವ ತಿಂಗಳ ಖರ್ಚು ನೋಡೋಣ?"),
        ["ml-IN"] = new("ഈ മാസം ഇതുവരെ", "കഴിഞ്ഞ മാസം",
            "{0} നിങ്ങൾ {1} ചെലവാക്കി.", "{0} ഏറ്റവും കൂടുതൽ ചെലവായത് {1}യിലാണ്, {2}.",
            "{0} അങ്ങനെയൊരു ചെലവ് കണ്ടില്ല.", "{0} എവിടെയൊക്കെ എത്ര ചെലവായെന്ന് നോക്കാം.",
            "മുമ്പത്തേക്കാൾ {0} കൂടുതൽ.", "മുമ്പത്തേക്കാൾ {0} കുറവ്.", "രണ്ടു തവണയും ഒരേ തുകയാണ്.",
            "പറയൂ, ഏത് ചെലവിനെക്കുറിച്ചാണ് അറിയേണ്ടത്?", "ഏത് മാസത്തെ ചെലവ് നോക്കാം?"),
        ["mr-IN"] = new("या महिन्यात आतापर्यंत", "गेल्या महिन्यात",
            "{0} तुमचा {1} खर्च झाला.", "{0} सगळ्यात जास्त खर्च {1} इथे झाला, {2}.",
            "{0} असा काही खर्च दिसत नाही.", "{0} कुठे किती खर्च झाला ते पाहूया.",
            "आधीपेक्षा {0} जास्त.", "आधीपेक्षा {0} कमी.", "दोन्ही वेळा सारखाच खर्च झाला.",
            "सांगा, कोणत्या खर्चाबद्दल जाणून घ्यायचंय?", "कोणत्या महिन्याचा खर्च पाहूया?"),
        ["pa-IN"] = new("ਇਸ ਮਹੀਨੇ ਹੁਣ ਤੱਕ", "ਪਿਛਲੇ ਮਹੀਨੇ",
            "{0} ਤੁਹਾਡੇ {1} ਖਰਚ ਹੋਏ ਨੇ।", "{0} ਸਭ ਤੋਂ ਵੱਧ ਖਰਚਾ {1} ’ਤੇ ਹੋਇਆ, {2}।",
            "{0} ਅਜਿਹਾ ਕੋਈ ਖਰਚਾ ਨਹੀਂ ਮਿਲਿਆ।", "{0} ਵੇਖੋ ਕਿੱਥੇ ਕਿੰਨਾ ਖਰਚ ਹੋਇਆ।",
            "ਪਹਿਲਾਂ ਨਾਲੋਂ {0} ਵੱਧ।", "ਪਹਿਲਾਂ ਨਾਲੋਂ {0} ਘੱਟ।", "ਦੋਵੇਂ ਵਾਰ ਇੱਕੋ ਜਿੰਨਾ ਖਰਚ ਹੋਇਆ।",
            "ਦੱਸੋ, ਕਿਹੜੇ ਖਰਚੇ ਬਾਰੇ ਜਾਣਨਾ ਚਾਹੁੰਦੇ ਹੋ?", "ਕਿਹੜੇ ਮਹੀਨੇ ਦਾ ਖਰਚਾ ਵੇਖੀਏ?"),
        ["ta-IN"] = new("இந்த மாசம் இதுவரைக்கும்", "போன மாசம்",
            "{0} நீங்க {1} செலவு பண்ணியிருக்கீங்க.", "{0} அதிகமா செலவு பண்ணது {1}ல, {2}.",
            "{0} அப்படி ஒரு செலவு எதுவும் இல்லையே.", "{0} எங்க எவ்வளவு செலவாச்சுன்னு பார்க்கலாம்.",
            "முன்னாடியை விட {0} அதிகம்.", "முன்னாடியை விட {0} குறைவு.", "ரெண்டு தடவையும் ஒரே செலவுதான்.",
            "சொல்லுங்க, எந்த செலவைப் பத்தி தெரிஞ்சுக்கணும்?", "எந்த மாசத்து செலவைப் பார்க்கலாம்?"),
        ["te-IN"] = new("ఈ నెలలో ఇప్పటివరకు", "గత నెలలో",
            "{0} మీరు {1} ఖర్చు చేశారు.", "{0} ఎక్కువగా ఖర్చు చేసింది {1}లో, {2}.",
            "{0} అలాంటి ఖర్చేమీ కనిపించలేదు.", "{0} ఎక్కడెక్కడ ఎంత ఖర్చయిందో చూద్దాం.",
            "ఇంతకుముందు కంటే {0} ఎక్కువ.", "ఇంతకుముందు కంటే {0} తక్కువ.", "రెండుసార్లూ ఒకేంత ఖర్చయింది.",
            "చెప్పండి, ఏ ఖర్చు గురించి తెలుసుకోవాలి?", "ఏ నెల ఖర్చులు చూద్దాం?")
    };

    public static ConversationStyle? For(string code) => Styles.GetValueOrDefault(code);

    public string Period(DateOnly start, DateOnly end, DateOnly today, string language)
    {
        var current = new DateOnly(today.Year, today.Month, 1);
        if (start == current && end == today)
        {
            return ThisMonth;
        }
        if (start.Day == 1 && end.DayNumber + 1 == current.DayNumber && start.Month == end.Month && start.Year == end.Year)
        {
            return LastMonth;
        }
        var culture = CultureInfo.GetCultureInfo(language == "od-IN" ? "or-IN" : language);
        return start == end ? start.ToString("d MMMM yyyy", culture)
            : $"{start.ToString("d MMM yyyy", culture)} – {end.ToString("d MMM yyyy", culture)}";
    }

    public static string Amount(long minor) => SpendingTools.Money(minor).Replace(".00", "", StringComparison.Ordinal);

    public static string CoachPrompt(string language)
    {
        var target = ChatLanguages.CanSpeak(language) ? ChatLanguages.All[language] : "English";
        var example = language == "od-IN"
            ? " For Odia, use everyday spoken Odia, e.g. ‘ବାହାରୁ ଖାଇବା ଅର୍ଡର କରୁଛନ୍ତି ଯଦି, ଏଥର ଘରେ କିଛି ବନେଇ ଦେଖନ୍ତୁ ତ।’"
            : "";
        return $"Speak directly in everyday {target} in its native script. Use the phrasing of a friendly local speaker. " +
            "Match the person's level of formality and natural English mixing. Use short, easy-to-say sentences. " +
            "Skip greetings, headings, bullet points, textbook phrasing and generic praise. Give a concrete suggestion." + example;
    }
}
