namespace Octronic.Core;

public enum PricingMode { Fixed, Coverage }
public enum ColorMode { Monochrome, Color }
public sealed record PageAnalysis(int Number, bool HasColor, decimal CoveragePercent);
public sealed record CoverageBand(decimal ThroughPercent, decimal Price);
public sealed record PageCharge(int Number, bool IsColor, decimal CoveragePercent, decimal UnitPrice);
public sealed record Quote(string TariffVersion, PricingMode Mode, string Paper, int Copies,
    IReadOnlyList<PageCharge> Pages, decimal Total);

public sealed class Tariff
{
    private readonly CoverageBand[] monoBands, colorBands;
    public string Version { get; }
    public string Paper { get; }
    public decimal FixedMono { get; }
    public decimal FixedColor { get; }

    public Tariff(string version, string paper, decimal fixedMono, decimal fixedColor,
        IEnumerable<CoverageBand> monochrome, IEnumerable<CoverageBand> color)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(paper);
        ValidatePrice(fixedMono);
        ValidatePrice(fixedColor);
        Version = version; Paper = paper; FixedMono = fixedMono; FixedColor = fixedColor;
        monoBands = ValidateBands(monochrome);
        colorBands = ValidateBands(color);
    }
    private static void ValidatePrice(decimal price)
    {
        if (price < 0 || price > 1000000 || decimal.Round(price, 2) != price)
            throw new ArgumentOutOfRangeException(nameof(price));
    }
    private static CoverageBand[] ValidateBands(IEnumerable<CoverageBand> bands)
    {
        var result = bands.ToArray();
        decimal previous = 0;
        foreach (var band in result)
        {
            ValidatePrice(band.Price);
            if (band.ThroughPercent <= previous || band.ThroughPercent > 100)
                throw new ArgumentException("Coverage limits must increase up to 100.");
            previous = band.ThroughPercent;
        }
        if (previous != 100) throw new ArgumentException("Coverage bands must end at 100.");
        return result;
    }
    public decimal PriceFor(bool color, decimal coverage, PricingMode mode)
    {
        if (coverage is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(coverage));
        return mode switch {
            PricingMode.Fixed => color ? FixedColor : FixedMono,
            PricingMode.Coverage => (color ? colorBands : monoBands).First(b => coverage <= b.ThroughPercent).Price,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
}
public static class PricingEngine
{
    // Coverage describes the rendered page in the selected color mode, not measured ink consumption.
    public static Quote Calculate(Tariff tariff, IEnumerable<PageAnalysis> pages, int copies,
        ColorMode colorMode, PricingMode mode)
    {
        if (copies is < 1 or > 999) throw new ArgumentOutOfRangeException(nameof(copies));
        if (!Enum.IsDefined(colorMode)) throw new ArgumentOutOfRangeException(nameof(colorMode));
        var input = pages.ToArray();
        if (input.Length is < 1 or > 10000 || input.Select(p => p.Number).Distinct().Count() != input.Length
            || input.Any(p => p.Number < 1))
            throw new ArgumentException("Invalid page numbering or count.");
        var charges = input.OrderBy(p => p.Number).Select(p => {
            bool color = colorMode == ColorMode.Color && p.HasColor;
            return new PageCharge(p.Number, color, p.CoveragePercent, tariff.PriceFor(color, p.CoveragePercent, mode));
        }).ToArray();
        return new Quote(tariff.Version, mode, tariff.Paper, copies,
            Array.AsReadOnly(charges), charges.Sum(p => p.UnitPrice) * copies);
    }
}
