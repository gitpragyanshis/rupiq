namespace Rupiq.Contracts;

public static class Inr
{
    public const long PaisePerRupee = 100;
    public const long MaxExpenseMinor = 99_999_999L * PaisePerRupee;

    public static decimal ToRupees(long paise) => (decimal)paise / PaisePerRupee;

    public static bool TryToPaise(decimal rupees, out long paise)
    {
        paise = 0;
        if (rupees <= 0 || rupees > ToRupees(MaxExpenseMinor))
        {
            return false;
        }

        var scaled = rupees * PaisePerRupee;
        if (scaled != decimal.Truncate(scaled))
        {
            return false;
        }

        paise = (long)scaled;
        return true;
    }
}
