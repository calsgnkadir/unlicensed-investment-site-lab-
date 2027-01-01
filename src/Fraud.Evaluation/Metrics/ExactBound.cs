using System.Globalization;

namespace Fraud.Evaluation.Metrics;

/// <summary>
/// Tek yönlü %95 kesin (Clopper-Pearson) üst sınır: "n birimde k alarm gördük, gerçek oran en fazla ne olabilir?"
/// </summary>
/// <remarks>
/// Tanım: P(X ≤ k | n, p) = 0,05 olan p. Gerçek oran bundan büyük olsaydı, bu kadar az alarm görme olasılığı %5'in altında
/// kalırdı. Neden bootstrap değil: 0 alarmda bootstrap aralığı [0, 0] çıkar ve "yanlış alarm yok" der; bu sınır belirsizliği
/// gösterir. Birimlerin bağımsız olduğunu varsayar.
/// </remarks>
public static class ExactBound
{
    private const double Alpha = 0.05;

    public static double Upper(int hits, int total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hits);
        ArgumentOutOfRangeException.ThrowIfLessThan(total, Math.Max(1, hits));
        if (hits == total)
        {
            return 1;
        }

        // P(X ≤ k | p), p büyüdükçe azalır. Bu yüzden aranan p ikiye bölerek bulunur.
        double low = 0, high = 1;
        for (var i = 0; i < 100; i++)
        {
            var middle = (low + high) / 2;
            if (AtMost(hits, total, middle) > Alpha)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return high;
    }

    /// <summary>Üst sınırın metni, "en fazla %2,1". Yukarı yuvarlanır: yazılan sınır gerçek sınırdan küçük olmasın.</summary>
    public static string UpperText(int hits, int total) =>
        "en fazla %" + Tenths(Math.Ceiling(Upper(hits, total) * 1000));

    /// <summary>Alt sınır, aynı hesabın tersi: isabet etmeyenlerin üst sınırı. Aşağı yuvarlanır.</summary>
    public static string LowerText(int hits, int total) =>
        "en az %" + Tenths(Math.Floor((1 - Upper(total - hits, total)) * 1000));

    private static string Tenths(double perMille) => (perMille / 10).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>Binom: n denemede en çok k isabet olasılığı. Logaritmayla, büyük n'de taşma olmasın.</summary>
    private static double AtMost(int k, int n, double p)
    {
        double sum = 0, logChoose = 0;
        for (var i = 0; i <= k; i++)
        {
            sum += Math.Exp(logChoose + (i * Math.Log(p)) + ((n - i) * Math.Log(1 - p)));
            logChoose += Math.Log(n - i) - Math.Log(i + 1);
        }

        return sum;
    }
}
