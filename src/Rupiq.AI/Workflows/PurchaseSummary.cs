namespace Rupiq.AI.Workflows;

// Spoken summaries use server-calculated values. Keep the full breakdown on screen.
internal static class PurchaseSummary
{
    private sealed record Phrasing(string Summary, string[] Groceries);
    private static readonly string[] Products = ["Rice", "Milk", "Lentils", "Wheat flour", "Mustard oil", "Cashews", "Paneer", "Mixed vegetables", "Seasonal fruit"];
    private static readonly Dictionary<string, Phrasing> Styles = new()
    {
        ["en-IN"] = new("You spent {0} in total. You spent the most on {1}, at {2}.", Products),
        ["od-IN"] = new("ମୋଟ {0} ଖର୍ଚ୍ଚ ହେଇଛି। ସବୁଠୁ ବେଶି ଖର୍ଚ୍ଚ ହେଇଛି {1}ରେ, {2}।",
            ["ଚାଉଳ", "କ୍ଷୀର", "ଡାଲି", "ଅଟା", "ସୋରିଷ ତେଲ", "କାଜୁ", "ପନିର", "ପନିପରିବା", "ଫଳ"]),
        ["hi-IN"] = new("आपने कुल {0} खर्च किए। सबसे ज़्यादा खर्च {1} पर हुआ, {2}।",
            ["चावल", "दूध", "दाल", "आटा", "सरसों का तेल", "काजू", "पनीर", "सब्ज़ियाँ", "मौसमी फल"]),
        ["kn-IN"] = new("ಒಟ್ಟು {0} ಖರ್ಚಾಗಿದೆ. ಅತಿ ಹೆಚ್ಚು ಖರ್ಚಾಗಿದ್ದು {1} ಮೇಲೆ, {2}.",
            ["ಅಕ್ಕಿ", "ಹಾಲು", "ಬೇಳೆ", "ಗೋಧಿ ಹಿಟ್ಟು", "ಸಾಸಿವೆ ಎಣ್ಣೆ", "ಗೋಡಂಬಿ", "ಪನೀರ್", "ತರಕಾರಿಗಳು", "ಹಣ್ಣುಗಳು"]),
        ["te-IN"] = new("మొత్తం {0} ఖర్చయింది. ఎక్కువగా {1} మీద {2} ఖర్చయింది.",
            ["బియ్యం", "పాలు", "పప్పు", "గోధుమ పిండి", "ఆవ నూనె", "జీడిపప్పు", "పనీర్", "కూరగాయలు", "పండ్లు"]),
        ["ta-IN"] = new("மொத்தம் {0} செலவாகியிருக்கு. அதுல அதிகமா {1} வாங்க {2} செலவாகியிருக்கு.",
            ["அரிசி", "பால்", "பருப்பு", "கோதுமை மாவு", "கடுகு எண்ணெய்", "முந்திரி", "பனீர்", "காய்கறிகள்", "பழங்கள்"]),
        ["ml-IN"] = new("മൊത്തം {0} ചെലവായി. ഏറ്റവും കൂടുതൽ ചെലവായത് {1} വാങ്ങാനാണ്, {2}.",
            ["അരി", "പാൽ", "പരിപ്പ്", "ഗോതമ്പുപൊടി", "കടുകെണ്ണ", "കശുവണ്ടി", "പനീർ", "പച്ചക്കറികൾ", "പഴങ്ങൾ"]),
        ["mr-IN"] = new("एकूण {0} खर्च झाले. सगळ्यात जास्त खर्च {1} खरेदीवर झाला, {2}.",
            ["तांदूळ", "दूध", "डाळ", "गव्हाचं पीठ", "मोहरीचं तेल", "काजू", "पनीर", "भाज्या", "फळं"]),
        ["pa-IN"] = new("ਕੁੱਲ {0} ਖਰਚ ਹੋਏ। ਸਭ ਤੋਂ ਵੱਧ ਖਰਚਾ {1} ਉੱਤੇ ਹੋਇਆ, {2}।",
            ["ਚੌਲ", "ਦੁੱਧ", "ਦਾਲ", "ਆਟਾ", "ਸਰ੍ਹੋਂ ਦਾ ਤੇਲ", "ਕਾਜੂ", "ਪਨੀਰ", "ਸਬਜ਼ੀਆਂ", "ਫਲ"]),
        ["bn-IN"] = new("মোট খরচ হয়েছে {0}। সবচেয়ে বেশি খরচ হয়েছে {1} কিনতে, {2}।",
            ["চাল", "দুধ", "ডাল", "আটা", "সরিষার তেল", "কাজু", "পনির", "শাকসবজি", "ফল"]),
        ["gu-IN"] = new("કુલ {0} ખર્ચ થયા. સૌથી વધુ ખર્ચ {1} પાછળ થયો, {2}.",
            ["ચોખા", "દૂધ", "દાળ", "ઘઉંનો લોટ", "સરસવનું તેલ", "કાજુ", "પનીર", "શાકભાજી", "ફળ"])
    };

    public static string Incomplete(string language) => language switch
    {
        "od-IN" => "କିଛି ରସିଦରେ ଜିନିଷର ବିବରଣୀ ନାହିଁ।",
        "hi-IN" => "कुछ रसीदों में सामान का विवरण नहीं है।",
        "kn-IN" => "ಕೆಲವು ರಸೀದಿಗಳಲ್ಲಿ ವಸ್ತುಗಳ ವಿವರಗಳಿಲ್ಲ.",
        "te-IN" => "కొన్ని రసీదుల్లో వస్తువుల వివరాలు లేవు.",
        "ta-IN" => "சில ரசீதுகளில் பொருள் விவரங்கள் இல்லை.",
        "ml-IN" => "ചില രസീതുകളിൽ സാധനങ്ങളുടെ വിവരങ്ങൾ ഇല്ല.",
        "mr-IN" => "काही पावत्यांमध्ये वस्तूंचा तपशील नाही.",
        "pa-IN" => "ਕੁਝ ਰਸੀਦਾਂ ਵਿੱਚ ਵਸਤੂਆਂ ਦਾ ਵੇਰਵਾ ਨਹੀਂ ਹੈ।",
        "bn-IN" => "কিছু রসিদে পণ্যের বিবরণ নেই।",
        "gu-IN" => "કેટલીક રસીદોમાં વસ્તુઓની વિગતો નથી.",
        _ => "Some receipts lack item details."
    };

    public static string Name(string name, string language)
    {
        var index = Array.FindIndex(Products, p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && Styles.TryGetValue(language, out var style) ? style.Groceries[index] : name;
    }

    public static string Describe(string language, string total, string product, string amount) =>
        string.Format(Styles[language].Summary, total, product, amount);
}
