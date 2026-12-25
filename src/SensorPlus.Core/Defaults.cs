namespace SensorPlus.Core;

/// <summary>What a sensor gets the first time it is seen.</summary>
public static class Defaults
{
    /// <summary>Limits written by the maker of the part, not something measured now.</summary>
    public static bool IsLimit(Reading r) =>
        r.Kind == SensorKind.Temperature
        && (r.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase)
            || r.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase)
            || r.Name.Contains("Limit", StringComparison.OrdinalIgnoreCase)
            || r.Name.Contains("Resolution", StringComparison.OrdinalIgnoreCase)
            || r.Name.Contains("Distance to TjMax", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// More sensors of a part that already has its main one ("#1", "#2"...): a PC with many disks would fill the 32
    /// places of SpeedFan's format with them.
    /// </summary>
    public static bool IsSecondary(Reading r) =>
        r.Kind == SensorKind.Temperature && r.Class is (HardwareClass.Storage or HardwareClass.Gpu) && r.Name.Contains('#');

    public static SensorConfig For(Reading r, int order)
    {
        (double? wanted, double? warning) = Thresholds(r);
        return new SensorConfig
        {
            Id = r.Id,
            Order = order,
            Hidden = IsLimit(r),
            NoSlot = IsLimit(r) || IsSecondary(r),
            Wanted = wanted,
            Warning = warning,
        };
    }

    private static (double?, double?) Thresholds(Reading r)
    {
        if (r.Kind != SensorKind.Temperature || IsLimit(r))
        {
            return (null, null);
        }
        bool memory = r.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase);
        bool hotSpot = r.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase);
        return r.Class switch
        {
            HardwareClass.Cpu => (85, 95),
            HardwareClass.Gpu => memory || hotSpot ? (90, 100) : (75, 85),
            HardwareClass.Storage => r.Id.Contains("nvme", StringComparison.OrdinalIgnoreCase)
                || r.Hardware.Contains("nvme", StringComparison.OrdinalIgnoreCase) ? (65, 75) : (50, 60),
            // the makers give 85 degrees as the limit of the modules
            HardwareClass.Memory => (65, 80),
            HardwareClass.Motherboard => Board(r.Name),
            _ => (null, null),
        };
    }

    /// <summary>Only what has a name: of a probe called "Temperature #3" nobody knows what is too much.</summary>
    private static (double?, double?) Board(string name)
    {
        bool Has(string s) => name.Contains(s, StringComparison.OrdinalIgnoreCase);
        return Has("VRM") ? (90, 105)
            : Has("CPU") ? (85, 95)
            : Has("Chipset") || Has("PCH") ? (80, 95)
            : Has("Motherboard") || Has("System") ? (60, 75)
            : (null, null);
    }

    /// <summary>The thresholds of RAM and motherboard came with 0.1.8: given once to the sensors that had none, then they are the user's.</summary>
    public static bool AddThresholds(Settings settings, IReadOnlyList<Reading> all)
    {
        bool changed = false;
        foreach (Reading r in all.Where(r => r.Kind == SensorKind.Temperature && r.Class is HardwareClass.Memory or HardwareClass.Motherboard))
        {
            SensorConfig c = settings.Sensors[r.Id];
            if (c.LimitsProposed)
            {
                continue;
            }
            (double? wanted, double? warning) = Thresholds(r);
            if (c.Wanted == null && c.Warning == null)
            {
                (c.Wanted, c.Warning) = (wanted, warning);
            }
            c.LimitsProposed = changed = true;
        }
        return changed;
    }

    public static bool IsPump(string name) => name.Contains("Pump", StringComparison.OrdinalIgnoreCase);

    /// <summary>A pump seen turning gets an alarm for when it stops: with liquid cooling it is the fault that does most harm.</summary>
    public static bool WatchPumps(Settings settings, IReadOnlyList<Reading> all)
    {
        bool changed = false;
        foreach (Reading r in all.Where(r => r.Kind == SensorKind.Fan && r.Value > 800 && IsPump(r.Name)))
        {
            SensorConfig c = settings.Sensors[r.Id];
            if (!c.LowProposed)
            {
                (c.Low, c.LowProposed) = (c.Low ?? 500, true);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Graphics inside the CPU: AMD calls it "Radeon(TM) Graphics", Intel "UHD", "HD" or "Iris".</summary>
    public static bool IsIntegrated(string gpu) =>
        gpu.EndsWith("Graphics", StringComparison.OrdinalIgnoreCase)
        || gpu.Contains(" UHD ", StringComparison.OrdinalIgnoreCase)
        || gpu.Contains(" HD Graphics ", StringComparison.OrdinalIgnoreCase)
        || gpu.Contains(" Iris", StringComparison.OrdinalIgnoreCase);

    /// <summary>First choice for the big tiles: CPU, GPU, then fans that are turning and disks, up to six.</summary>
    public static IReadOnlyList<Reading> Pins(IReadOnlyList<Reading> all)
    {
        var pins = new List<Reading>();
        void Add(Reading? r)
        {
            if (r != null && pins.Count < 6 && !pins.Contains(r))
            {
                pins.Add(r);
            }
        }
        // of a disk only the main temperature, not the sensors "#1", "#2" it also has
        IEnumerable<Reading> Temps(HardwareClass c) =>
            all.Where(r => r.Class == c && r.Kind == SensorKind.Temperature && r.Value.HasValue && !IsLimit(r)
                && (c != HardwareClass.Storage || r.Name == "Temperature"));

        Add(Temps(HardwareClass.Cpu).FirstOrDefault(r => r.Name.Contains("Tctl/Tdie") || r.Name.Contains("Package"))
            ?? Temps(HardwareClass.Cpu).FirstOrDefault());
        Add(Temps(HardwareClass.Gpu).OrderBy(r => IsIntegrated(r.Hardware)).FirstOrDefault());
        foreach (Reading r in all.Where(r => r.Kind == SensorKind.Fan && r.Value > 0 && r.Class == HardwareClass.Motherboard).Take(2))
        {
            Add(r);
        }
        foreach (Reading r in Temps(HardwareClass.Storage).OrderByDescending(r => r.Value))
        {
            Add(r);
        }
        return pins;
    }

    /// <summary>
    /// Gives the first free place to the sensors that never had one. A place once given is never moved: skins point to it.
    /// </summary>
    public static bool AssignSlots(Settings settings, IReadOnlyList<Reading> all)
    {
        bool changed = false;
        if (settings.SlotRules < 2)
        {
            // places given by the first builds to secondary sensors are freed; every other number stays where it is
            foreach (Reading r in all.Where(IsSecondary))
            {
                SensorConfig c = settings.Sensors[r.Id];
                if (!c.SlotByHand)
                {
                    c.Slot = null;
                    c.NoSlot = true;
                }
            }
            settings.SlotRules = 2;
            changed = true;
        }
        foreach (SensorKind kind in new[] { SensorKind.Temperature, SensorKind.Fan, SensorKind.Voltage })
        {
            var ids = all.Where(r => r.Kind == kind).Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string part = "/" + kind.ToString().ToLowerInvariant() + "/";
            // sensors not present now (a disk unplugged) keep their place
            HashSet<int> used = settings.Sensors.Values
                .Where(c => c.Slot.HasValue && (ids.Contains(c.Id) || c.Id.Contains(part, StringComparison.OrdinalIgnoreCase)))
                .Select(c => c.Slot!.Value).ToHashSet();
            int next = 0;
            foreach (Reading r in all.Where(r => r.Kind == kind))
            {
                SensorConfig c = settings.Sensors[r.Id];
                // no value yet (probe not connected): no place taken until it has one
                if (c.Slot.HasValue || c.NoSlot || !r.Value.HasValue)
                {
                    continue;
                }
                while (used.Contains(next))
                {
                    next++;
                }
                if (next >= SpeedFanLayout.Slots)
                {
                    break;
                }
                c.Slot = next;
                used.Add(next);
                changed = true;
            }
        }
        return changed;
    }
}
