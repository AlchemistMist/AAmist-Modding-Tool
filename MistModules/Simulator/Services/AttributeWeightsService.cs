// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Db.Game;
namespace MistModules.Simulator.Services;
public sealed record AttributeSlot(string Name, bool Weapon, float Factor);
public sealed record AttributeGrade(string Name, float Multiplier);
public sealed record AttributeWeight(long Id, int[] Values, string Alias = "")
{
    // Ignore attribute identity, order, zeros, and common scaling when grouping ratios.
    public int[] RatioParts
    {
        get
        {
            var parts = Values.Where(v => v > 0).OrderDescending().ToArray();
            if (parts.Length == 0) return [];
            var divisor = parts.Aggregate(Gcd);
            return parts.Select(v => v / divisor).ToArray();
        }
    }
    public string RatioKey => string.Join(":", RatioParts);
    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
    // Compare actual weights, not percentages: proportional but different values still need attention.
    public bool AliasMismatch
    {
        get
        {
            var names = new[] { "str", "dex", "sta", "int", "spi" };
            var seen = new HashSet<int>();
            foreach (var entry in Alias.Split(','))
            {
                var pair = entry.Split(':');
                if (pair.Length != 2) return true;
                var index = Array.FindIndex(names, name => name.Equals(pair[0].Trim(), StringComparison.OrdinalIgnoreCase));
                if (index < 0 || !seen.Add(index) || !int.TryParse(pair[1].Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var value) || value != Values[index]) return true;
            }
            return seen.Count != names.Length;
        }
    }
    public string AliasTooltip => UiText.Format("Simulator.AliasTooltipFormat", Alias) + (AliasMismatch
        ? "\n" + UiText.Format("Simulator.AliasMismatchTooltipFormat", Values[0], Values[1], Values[2], Values[3], Values[4])
        : "");
    public string Percentage(int index) => $"{(Values.Sum() > 0 ? Values[index] * 100d / Values.Sum() : 0):0.##}%";
    public string Str => Percentage(0);
    public string Dex => Percentage(1);
    public string Sta => Percentage(2);
    public string Int => Percentage(3);
    public string Spi => Percentage(4);
}
public sealed record AttributeWeightsData(float Item, float Wearable, float Holdable, float Exponent, List<AttributeSlot> Slots, List<AttributeGrade> Grades, List<AttributeWeight> Weights);
public sealed class AttributeWeightsService(GameDatabase database)
{
    public AttributeWeightsData Load()
    {
        using var connection = database.OpenConnection(); // Read-only connection, no writes in this mode.
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT item_stat_const, wearable_stat_const, holdable_stat_const, stat_value_const FROM item_configs ORDER BY id LIMIT 1";
        float item, wearable, holdable, exponent;
        using (var r = command.ExecuteReader())
        {
            if (!r.Read()) throw new InvalidOperationException(UiText.Get("Simulator.ItemStatConfigurationMissing"));
            item = r.GetFloat(0); wearable = r.GetFloat(1); holdable = r.GetFloat(2); exponent = r.GetFloat(3);
            if (exponent <= 0) throw new InvalidOperationException(UiText.Get("Simulator.StatValueConstantMustBePositive"));
        }
        List<AttributeSlot> slots = []; List<AttributeGrade> grades = []; List<AttributeWeight> weights = [];
        command.CommandText = "SELECT e.name, w.coverage FROM wearable_slots w JOIN enum_equip_slot_types e ON e.id=w.slot_type_id ORDER BY w.slot_type_id";
        using (var r = command.ExecuteReader()) while (r.Read()) slots.Add(new(r.GetString(0), false, r.GetFloat(1)));
        command.CommandText = "SELECT DISTINCT name, stat_multiplier FROM holdables WHERE id > 0 ORDER BY name, stat_multiplier";
        using (var r = command.ExecuteReader()) while (r.Read()) slots.Add(new(UiText.Format("Simulator.WeaponSlotMultiplierFormat", r.GetString(0), r.GetFloat(1)), true, r.GetFloat(1)));
        command.CommandText = "SELECT name, stat_multiplier FROM item_grades ORDER BY id";
        using (var r = command.ExecuteReader()) while (r.Read()) grades.Add(new(r.GetString(0), r.GetFloat(1)));
        command.CommandText = "SELECT id, str_weight, dex_weight, sta_weight, int_weight, spi_weight, alias FROM equip_item_attr_modifiers ORDER BY id";
        using (var r = command.ExecuteReader()) while (r.Read()) weights.Add(new(r.GetInt64(0), Enumerable.Range(1, 5).Select(r.GetInt32).ToArray(), r.IsDBNull(6) ? "" : r.GetString(6)));
        return new(item, wearable, holdable, exponent, slots, grades, weights);
    }
    // Server Armor/Accessory/Weapon stat getters, including the weapon's second rounding step.
    public static int[] Calculate(AttributeWeightsData data, AttributeSlot slot, AttributeGrade grade, AttributeWeight weights, int level)
    {
        var count = weights.Values.Count(v => v > 0); var total = weights.Values.Sum();
        if (count == 0 || total <= 0) return new int[5];
        var mod = (float)Math.Pow(count == 1 ? 3f : count == 2 ? 1.5f : 1f, 1f / (data.Exponent * 0.0099999998f));
        var temp = data.Item * 0.0099999998f * Math.Clamp(level, 1, 100) * mod * (slot.Weapon ? data.Holdable : data.Wearable) * 0.0099999998f;
        if (!slot.Weapon) temp *= slot.Factor * 0.01f;
        return weights.Values.Select(w => {
            var raw = count * temp * w * 1f / total * grade.Multiplier * 0.0099999998f + 0.5f;
            if (!float.IsFinite(raw) || raw < 0 || raw >= int.MaxValue) throw new ArgumentOutOfRangeException(nameof(data));
            var value = (int)raw;
            if (!slot.Weapon) return value;
            var weaponValue = value * slot.Factor * 0.0099999998f + 0.5f;
            if (!float.IsFinite(weaponValue) || weaponValue < 0 || weaponValue >= int.MaxValue) throw new ArgumentOutOfRangeException(nameof(data));
            return (int)weaponValue;
        }).ToArray();
    }
}
