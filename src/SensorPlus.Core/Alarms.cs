namespace SensorPlus.Core;

/// <summary>An alarm that begins, or ends.</summary>
public sealed record AlarmEvent(DateTime Time, bool Begins, string Id, string Name, SensorKind Kind, string Unit, double? Value, double Limit, bool TooLow);

/// <summary>Turns the state of each reading into alarms worth telling: a single odd reading is not one.</summary>
public sealed class AlarmWatch
{
    /// <summary>Out of its limits this long: a pump that stops is told at once, a temperature that passes by is not.</summary>
    public static readonly TimeSpan BeginLow = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan BeginHigh = TimeSpan.FromSeconds(30);

    /// <summary>Back inside this long for the alarm to end.</summary>
    public static readonly TimeSpan End = TimeSpan.FromSeconds(15);

    private sealed class Item
    {
        public DateTime Since;
        public bool Out;
        public bool Active;
        public AlarmEvent? Told;
    }

    private readonly Dictionary<string, Item> _items = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<AlarmEvent> Active => _items.Values.Where(i => i.Active).Select(i => i.Told!);

    public IReadOnlyList<AlarmEvent> Look(IReadOnlyList<SensorState> sensors, DateTime now)
    {
        var events = new List<AlarmEvent>();
        foreach (SensorState s in sensors)
        {
            bool isOut = s.Alarm == AlarmState.Alarm;
            if (!_items.TryGetValue(s.Raw.Id, out Item? i))
            {
                if (!isOut)
                {
                    continue;
                }
                _items[s.Raw.Id] = i = new Item { Out = true, Since = now };
            }
            if (i.Out != isOut)
            {
                (i.Out, i.Since) = (isOut, now);
            }
            // no reading: nothing is known, so an alarm neither begins nor ends
            if (s.Value == null)
            {
                i.Since = now;
                continue;
            }
            if (i.Out && !i.Active && now - i.Since >= (s.TooLow ? BeginLow : BeginHigh))
            {
                i.Active = true;
                i.Told = Event(s, now, true);
                events.Add(i.Told);
            }
            else if (!i.Out && i.Active && now - i.Since >= End)
            {
                i.Active = false;
                events.Add(i.Told! with { Time = now, Begins = false, Value = s.Value });
            }
        }
        return events;
    }

    private static AlarmEvent Event(SensorState s, DateTime now, bool begins) => new(now, begins, s.Raw.Id, s.Name, s.Raw.Kind, s.Raw.Unit,
        s.Value, s.TooLow ? s.Config.Low!.Value : s.Config.Warning!.Value, s.TooLow);
}
