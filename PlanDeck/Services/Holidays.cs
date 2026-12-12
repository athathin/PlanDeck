using System.Globalization;

namespace PlanDeck.Services;

/// <summary>
/// Public holidays, worked out here (no internet): fixed days, days counted from Easter (Western, or Orthodox for Greece and
/// Cyprus) and "the first Monday of May" kinds. National holidays only (no regional ones). The same rules as the phone app's
/// Holidays.kt. Shown in the calendar as all-day items that can't be changed; never saved in the plan.
/// </summary>
internal static class Holidays
{
    public static readonly (string Code, string Name)[] Countries =
    [
        ("", "None"), ("GR", "Greece"), ("CY", "Cyprus"), ("GB", "United Kingdom"), ("IE", "Ireland"), ("US", "United States"),
        ("DE", "Germany"), ("FR", "France"), ("IT", "Italy"), ("ES", "Spain"), ("NL", "Netherlands")
    ];

    private static string? _country;

    /// <summary>The country shown (from the settings; set again when it changes there).</summary>
    public static string Country
    {
        get => _country ??= Store.Current.Holidays;
        set => _country = value;
    }

    /// <summary>The country this PC is set to, when it is one of <see cref="Countries"/>.</summary>
    public static string Default()
    {
        try
        {
            var region = RegionInfo.CurrentRegion.TwoLetterISORegionName.ToUpperInvariant();
            return Countries.Any(c => c.Code == region && c.Code != "") ? region : "";
        }
        catch { return ""; }
    }

    public static bool IsHoliday(CalEvent e) => e.Id.StartsWith("holiday:", StringComparison.Ordinal);

    /// <summary>The holidays of <paramref name="country"/> overlapping [from, to).</summary>
    public static IEnumerable<Occurrence> Between(string country, DateTime from, DateTime to)
    {
        if (string.IsNullOrEmpty(country)) yield break;
        for (var year = from.Year; year <= to.Year; year++)
            foreach (var (day, name) in For(country, year))
            {
                var start = day.ToDateTime(TimeOnly.MinValue);
                if (start >= to || start.AddDays(1) <= from) continue;
                var e = new CalEvent { Id = $"holiday:{country}:{day:yyyy-MM-dd}:{name}", Title = name, Start = start, End = start.AddDays(1), AllDay = true, Color = "Gray" };
                yield return new Occurrence(e, start, e.End);
            }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, int), List<(DateOnly, string)>> Cache = new();

    /// <summary>The holidays of a year, in order (worked out once per country and year).</summary>
    public static List<(DateOnly Day, string Name)> For(string country, int year) => Cache.GetOrAdd((country, year), k => Compute(k.Item1, k.Item2));

    private static List<(DateOnly Day, string Name)> Compute(string country, int year)
    {
        var list = new List<(DateOnly, string)>();
        void Add(DateOnly d, string name) => list.Add((d, name));
        void Fixed(int month, int day, string name) => Add(new DateOnly(year, month, day), name);
        var we = WesternEaster(year);
        var oe = OrthodoxEaster(year);
        switch (country)
        {
            case "GR":
                Fixed(1, 1, "New Year's Day"); Fixed(1, 6, "Epiphany"); Add(oe.AddDays(-48), "Clean Monday");
                Fixed(3, 25, "Independence Day"); Add(oe.AddDays(-2), "Good Friday"); Add(oe, "Easter Sunday"); Add(oe.AddDays(1), "Easter Monday");
                Fixed(5, 1, "Labour Day"); Add(oe.AddDays(50), "Whit Monday"); Fixed(8, 15, "Assumption of Mary"); Fixed(10, 28, "Ochi Day");
                Fixed(12, 25, "Christmas Day"); Fixed(12, 26, "Synaxis of the Mother of God");
                break;
            case "CY":
                Fixed(1, 1, "New Year's Day"); Fixed(1, 6, "Epiphany"); Add(oe.AddDays(-48), "Green Monday"); Fixed(3, 25, "Greek Independence Day");
                Fixed(4, 1, "Cyprus National Day"); Add(oe.AddDays(-2), "Good Friday"); Add(oe, "Easter Sunday"); Add(oe.AddDays(1), "Easter Monday");
                Add(oe.AddDays(2), "Easter Tuesday"); Fixed(5, 1, "Labour Day"); Add(oe.AddDays(50), "Whit Monday"); Fixed(8, 15, "Assumption of Mary");
                Fixed(10, 1, "Independence Day"); Fixed(10, 28, "Ochi Day"); Fixed(12, 24, "Christmas Eve"); Fixed(12, 25, "Christmas Day");
                Fixed(12, 26, "Boxing Day");
                break;
            case "GB":
                Substitute(list, new DateOnly(year, 1, 1), "New Year's Day");
                Add(we.AddDays(-2), "Good Friday"); Add(we.AddDays(1), "Easter Monday");
                Add(Nth(year, 5, DayOfWeek.Monday, 1), "Early May bank holiday"); Add(Nth(year, 5, DayOfWeek.Monday, -1), "Spring bank holiday");
                Add(Nth(year, 8, DayOfWeek.Monday, -1), "Summer bank holiday");
                Substitute(list, new DateOnly(year, 12, 25), "Christmas Day"); Substitute(list, new DateOnly(year, 12, 26), "Boxing Day");
                break;
            case "IE":
                Fixed(1, 1, "New Year's Day");
                var feb1 = new DateOnly(year, 2, 1);
                Add(feb1.DayOfWeek == DayOfWeek.Friday ? feb1 : Nth(year, 2, DayOfWeek.Monday, 1), "St Brigid's Day");
                Fixed(3, 17, "St Patrick's Day"); Add(we.AddDays(1), "Easter Monday"); Add(Nth(year, 5, DayOfWeek.Monday, 1), "May bank holiday");
                Add(Nth(year, 6, DayOfWeek.Monday, 1), "June bank holiday"); Add(Nth(year, 8, DayOfWeek.Monday, 1), "August bank holiday");
                Add(Nth(year, 10, DayOfWeek.Monday, -1), "October bank holiday"); Fixed(12, 25, "Christmas Day"); Fixed(12, 26, "St Stephen's Day");
                break;
            case "US":
                Fixed(1, 1, "New Year's Day"); Add(Nth(year, 1, DayOfWeek.Monday, 3), "Martin Luther King Jr. Day");
                Add(Nth(year, 2, DayOfWeek.Monday, 3), "Presidents' Day"); Add(Nth(year, 5, DayOfWeek.Monday, -1), "Memorial Day");
                Fixed(6, 19, "Juneteenth"); Fixed(7, 4, "Independence Day"); Add(Nth(year, 9, DayOfWeek.Monday, 1), "Labor Day");
                Add(Nth(year, 10, DayOfWeek.Monday, 2), "Columbus Day"); Fixed(11, 11, "Veterans Day");
                Add(Nth(year, 11, DayOfWeek.Thursday, 4), "Thanksgiving"); Fixed(12, 25, "Christmas Day");
                break;
            case "DE":
                Fixed(1, 1, "New Year's Day"); Add(we.AddDays(-2), "Good Friday"); Add(we.AddDays(1), "Easter Monday"); Fixed(5, 1, "Labour Day");
                Add(we.AddDays(39), "Ascension Day"); Add(we.AddDays(50), "Whit Monday"); Fixed(10, 3, "German Unity Day");
                Fixed(12, 25, "Christmas Day"); Fixed(12, 26, "Second Day of Christmas");
                break;
            case "FR":
                Fixed(1, 1, "New Year's Day"); Add(we.AddDays(1), "Easter Monday"); Fixed(5, 1, "Labour Day"); Fixed(5, 8, "Victory in Europe Day");
                Add(we.AddDays(39), "Ascension Day"); Add(we.AddDays(50), "Whit Monday"); Fixed(7, 14, "Bastille Day"); Fixed(8, 15, "Assumption of Mary");
                Fixed(11, 1, "All Saints' Day"); Fixed(11, 11, "Armistice Day"); Fixed(12, 25, "Christmas Day");
                break;
            case "IT":
                Fixed(1, 1, "New Year's Day"); Fixed(1, 6, "Epiphany"); Add(we, "Easter Sunday"); Add(we.AddDays(1), "Easter Monday");
                Fixed(4, 25, "Liberation Day"); Fixed(5, 1, "Labour Day"); Fixed(6, 2, "Republic Day"); Fixed(8, 15, "Ferragosto");
                Fixed(11, 1, "All Saints' Day"); Fixed(12, 8, "Immaculate Conception"); Fixed(12, 25, "Christmas Day"); Fixed(12, 26, "St Stephen's Day");
                break;
            case "ES":
                Fixed(1, 1, "New Year's Day"); Fixed(1, 6, "Epiphany"); Add(we.AddDays(-2), "Good Friday"); Fixed(5, 1, "Labour Day");
                Fixed(8, 15, "Assumption of Mary"); Fixed(10, 12, "National Day"); Fixed(11, 1, "All Saints' Day"); Fixed(12, 6, "Constitution Day");
                Fixed(12, 8, "Immaculate Conception"); Fixed(12, 25, "Christmas Day");
                break;
            case "NL":
                Fixed(1, 1, "New Year's Day"); Add(we, "Easter Sunday"); Add(we.AddDays(1), "Easter Monday");
                var kings = new DateOnly(year, 4, 27);
                Add(kings.DayOfWeek == DayOfWeek.Sunday ? kings.AddDays(-1) : kings, "King's Day"); Fixed(5, 5, "Liberation Day");
                Add(we.AddDays(39), "Ascension Day"); Add(we.AddDays(49), "Whit Sunday"); Add(we.AddDays(50), "Whit Monday");
                Fixed(12, 25, "Christmas Day"); Fixed(12, 26, "Second Day of Christmas");
                break;
        }
        return list.OrderBy(x => x.Item1).ToList();
    }

    /// <summary>A UK holiday on a weekend also gives the next free weekday off ("substitute day").</summary>
    private static void Substitute(List<(DateOnly, string)> list, DateOnly day, string name)
    {
        list.Add((day, name));
        if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) return;
        var sub = day.AddDays(1);
        while (sub.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || list.Any(x => x.Item1 == sub)) sub = sub.AddDays(1);
        list.Add((sub, name + " (substitute day)"));
    }

    /// <summary>The nth (1..5, -1 = last) weekday of a month.</summary>
    private static DateOnly Nth(int year, int month, DayOfWeek day, int nth) =>
        DateOnly.FromDateTime(Repeats.NthWeekday(year, month, day, nth)!.Value);

    /// <summary>Easter Sunday (Gregorian, the anonymous algorithm).</summary>
    public static DateOnly WesternEaster(int y)
    {
        int a = y % 19, b = y / 100, c = y % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(y, month, day);
    }

    /// <summary>Orthodox Easter Sunday (the Julian computus, moved to the Gregorian calendar: +13 days for 1900–2099).</summary>
    public static DateOnly OrthodoxEaster(int y)
    {
        int a = y % 4, b = y % 7, c = y % 19, d = (19 * c + 15) % 30, e = (2 * a + 4 * b - d + 34) % 7;
        int month = (d + e + 114) / 31, day = (d + e + 114) % 31 + 1;
        var julianShift = y / 100 - y / 400 - 2;
        return new DateOnly(y, month, day).AddDays(julianShift);
    }
}
