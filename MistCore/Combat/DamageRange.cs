// Author: AAmistAI
using MistCore.Localisation;

namespace MistCore.Combat;

/// <summary>Continuous damage bounds. Values remain unrounded until the caller requests packet damage.</summary>
public readonly record struct DamageRange
{
    public float Minimum { get; }
    public float Maximum { get; }
    public double Mean => ((double)Minimum + Maximum) / 2;

    public DamageRange(float minimum, float maximum)
    {
        if (!float.IsFinite(minimum) || !float.IsFinite(maximum) || minimum > maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum), UiText.Get("Simulator.InvalidDamageBounds"));
        Minimum = minimum;
        Maximum = maximum;
    }

    public DamageRange Scale(float multiplier)
    {
        if (!float.IsFinite(multiplier)) throw new ArgumentOutOfRangeException(nameof(multiplier));
        var a = Minimum * multiplier;
        var b = Maximum * multiplier;
        return new(Math.Min(a, b), Math.Max(a, b));
    }

    public DamageRange Add(float amount) => new(Minimum + amount, Maximum + amount);
    public DamageRange RoundOutwards() => new(MathF.Floor(Minimum), MathF.Ceiling(Maximum));

    /// <summary>Matches the server's final cast to int, including truncation towards zero.</summary>
    public (int Minimum, int Maximum) ToPacketBounds() =>
        (checked((int)Minimum), checked((int)Maximum));
}
