using System.Globalization;
namespace Kit;

public partial class Css
{
    static bool ExpandFlex(Style result, string property, string value)
    {
        bool important = value.EndsWith("!important");
        string raw = (important ? value[..^10] : value).Trim();
        if (raw.Contains("var(")) return false;
        var words = ComputedValues.Split(raw, ' ').Where(w => w.Length != 0).ToArray();
        void Set(string key, string text)
        {
            if (important || !result.Get(key).EndsWith("!important"))
                result[key] = important ? text + "!important" : text;
        }
        if (property == "flex-flow")
        {
            string? direction = null, wrap = null;
            foreach (var word in words)
            {
                if (direction == null && word is "row" or "column" or "row-reverse" or "column-reverse") direction = word;
                else if (wrap == null && word is "nowrap" or "wrap" or "wrap-reverse") wrap = word;
                else return false;
            }
            Set("flex-direction", direction ?? "row");
            Set("flex-wrap", wrap ?? "nowrap");
            return true;
        }
        string? grow = null, shrink = null, basis = null;
        if (raw is "initial" or "unset" or "none" or "auto")
            (grow, shrink, basis) = (raw == "auto" ? "1" : "0", raw == "none" ? "0" : "1", "auto");
        else foreach (string word in words)
        {
            if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && float.IsFinite(n))
            {
                if (n < 0) return false;
                if (grow == null) grow = word;
                else if (shrink == null) shrink = word;
                else if (n == 0 && basis == null) basis = "0px";
                else return false;
            }
            else if (basis == null && (word is "auto" or "content" or "min-content" or "max-content" or "fit-content" ||
                     Style.Signed(word,100,16,-1) >= 0)) basis = word;
            else return false;
        }
        Set("flex-grow", grow ?? "1");
        Set("flex-shrink", shrink ?? "1");
        Set("flex-basis", basis ?? "0%");
        return true;
    }
}
