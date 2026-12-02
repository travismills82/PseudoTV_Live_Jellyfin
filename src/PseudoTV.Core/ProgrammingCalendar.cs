namespace PseudoTV.Core;

internal sealed class ProgrammingCalendar
{
    private readonly Change[] _changes;
    private readonly DateTimeOffset?[] _nextBoundaries;

    public ProgrammingCalendar(ScheduleBlock[] blocks, TimeZoneInfo zone, DateTimeOffset start, DateTimeOffset end)
    {
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime).AddDays(-1);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(end, zone).DateTime).AddDays(1);
        var events = CreateEvents(blocks, zone, first, last);
        var order = Comparer<ScheduleBlock>.Create((left, right) =>
        {
            var priority = right.Priority.CompareTo(left.Priority);
            return priority != 0 ? priority : left.Id.CompareTo(right.Id);
        });
        var active = new SortedDictionary<ScheduleBlock, int>(order);
        var changes = new List<Change> { new(DateTimeOffset.MinValue, null, false) };
        foreach (var bucket in events.GroupBy(item => item.Time).OrderBy(group => group.Key))
        {
            foreach (var item in bucket.OrderBy(item => item.Opening))
            {
                active.TryGetValue(item.Block, out var count);
                if (item.Opening)
                {
                    active[item.Block] = count + 1;
                }
                else if (count > 1)
                {
                    active[item.Block] = count - 1;
                }
                else
                {
                    active.Remove(item.Block);
                }
            }

            var chosen = active.Count > 0 ? active.First().Key : null;
            var previous = changes[^1].Block;
            if (chosen?.Id != previous?.Id)
            {
                changes.Add(new Change(bucket.Key, chosen, chosen?.FixedBoundaries == true || previous?.FixedBoundaries == true));
            }
        }

        _changes = changes.ToArray();
        _nextBoundaries = new DateTimeOffset?[_changes.Length];
        DateTimeOffset? next = null;
        for (var index = _changes.Length - 1; index >= 0; index--)
        {
            _nextBoundaries[index] = next;
            if (_changes[index].Fixed)
            {
                next = _changes[index].Time;
            }
        }
    }

    public (ScheduleBlock? Block, DateTimeOffset? Boundary) At(DateTimeOffset instant)
    {
        var low = 0;
        var high = _changes.Length;
        while (low + 1 < high)
        {
            var middle = low + ((high - low) / 2);
            if (_changes[middle].Time <= instant)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return (_changes[low].Block, _nextBoundaries[low]);
    }

    private static IEnumerable<CalendarEvent> CreateEvents(ScheduleBlock[] blocks, TimeZoneInfo zone, DateOnly first, DateOnly last)
    {
        for (var date = first; date <= last; date = date.AddDays(1))
        {
            foreach (var block in blocks.Where(block => Applies(block, date)))
            {
                var endDate = block.EndTime <= block.StartTime ? date.AddDays(1) : date;
                var start = Resolve(date, block.StartTime, zone, opening: true);
                var end = Resolve(endDate, block.EndTime, zone, opening: false);
                if (end > start)
                {
                    yield return new CalendarEvent(start, block, true);
                    yield return new CalendarEvent(end, block, false);
                }
            }
        }
    }

    private static bool Applies(ScheduleBlock block, DateOnly date) =>
        (block.Days.Length == 0 || block.Days.Contains(date.DayOfWeek)) &&
        (block.FirstDate is null || block.FirstDate <= date) &&
        (block.LastDate is null || block.LastDate >= date) &&
        (block.Month is null || block.Month == date.Month) &&
        (block.DayOfMonth is null || block.DayOfMonth == date.Day) &&
        (block.Holiday is null || IsHoliday(block.Holiday.Value, date));

    private static DateTimeOffset Resolve(DateOnly date, TimeOnly time, TimeZoneInfo zone, bool opening)
    {
        var local = date.ToDateTime(time);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local)
            ? (opening ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetAmbiguousTimeOffsets(local).Min())
            : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private static bool IsHoliday(Holiday holiday, DateOnly date) => holiday switch
    {
        Holiday.NewYearsDay => date is { Month: 1, Day: 1 },
        Holiday.ValentinesDay => date is { Month: 2, Day: 14 },
        Holiday.IndependenceDay => date is { Month: 7, Day: 4 },
        Holiday.Halloween => date is { Month: 10, Day: 31 },
        Holiday.Thanksgiving => date.Month == 11 && date.Day is >= 22 and <= 28 && date.DayOfWeek == DayOfWeek.Thursday,
        Holiday.ChristmasEve => date is { Month: 12, Day: 24 },
        Holiday.ChristmasDay => date is { Month: 12, Day: 25 },
        Holiday.NewYearsEve => date is { Month: 12, Day: 31 },
        Holiday.Easter => date == EasterDate(date.Year),
        _ => false
    };

    private static DateOnly EasterDate(int year)
    {
        // Gregorian computus.
        var goldenNumber = year % 19;
        var century = year / 100;
        var yearInCentury = year % 100;
        var solarCorrection = (19 * goldenNumber + century - century / 4 - (century - (century + 8) / 25 + 1) / 3 + 15) % 30;
        var weekdayCorrection = (32 + 2 * (century % 4) + 2 * (yearInCentury / 4) - solarCorrection - yearInCentury % 4) % 7;
        var lunarCorrection = (goldenNumber + 11 * solarCorrection + 22 * weekdayCorrection) / 451;
        var result = solarCorrection + weekdayCorrection - 7 * lunarCorrection + 114;
        return new DateOnly(year, result / 31, result % 31 + 1);
    }

    private sealed record CalendarEvent(DateTimeOffset Time, ScheduleBlock Block, bool Opening);
    private sealed record Change(DateTimeOffset Time, ScheduleBlock? Block, bool Fixed);
}
