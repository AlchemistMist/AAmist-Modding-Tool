// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;

namespace MistCore.Combat;

/// <summary>Restricted arithmetic evaluator for database stat formulas. Unknown symbols fail explicitly.</summary>
public static class CombatFormula
{
    public static float Evaluate(string expression, IReadOnlyDictionary<string, double> variables)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(variables);
        if (expression.Length > 4096) throw new FormatException(UiText.Get("Simulator.FormulaTooLong"));
        var parser = new Parser(expression, variables);
        var value = parser.Expression();
        parser.ExpectEnd();
        var result = (float)value;
        if (!float.IsFinite(result)) throw new FormatException(UiText.Get("Simulator.FormulaResultNotFinite"));
        return result;
    }

    private sealed class Parser(string text, IReadOnlyDictionary<string, double> variables)
    {
        private int _position, _depth;
        public double Expression()
        {
            if (++_depth > 64) throw new FormatException(UiText.Get("Simulator.FormulaNestingTooDeep"));
            try
            {
                var value = Product();
                while (true)
                {
                    if (Take('+')) value += Product();
                    else if (Take('-')) value -= Product();
                    else return value;
                }
            }
            finally { _depth--; }
        }
        private double Product()
        {
            var value = Unary();
            while (true)
            {
                if (Take('*')) value *= Unary();
                else if (Take('/')) value /= Unary();
                else return value;
            }
        }
        private double Unary()
        {
            if (++_depth > 64) throw new FormatException(UiText.Get("Simulator.FormulaNestingTooDeep"));
            try
            {
                if (Take('+')) return Unary();
                if (Take('-')) return -Unary();
                var value = Atom();
                return Take('^') ? Math.Pow(value, Unary()) : value;
            }
            finally { _depth--; }
        }
        private double Atom()
        {
            if (Take('(')) { var value = Expression(); Expect(')'); return value; }
            Skip();
            var start = _position;
            if (_position < text.Length && (char.IsLetter(text[_position]) || text[_position] == '_'))
            {
                while (_position < text.Length && (char.IsLetterOrDigit(text[_position]) || text[_position] == '_')) _position++;
                var name = text[start.._position];
                if (!Take('(')) return variables.TryGetValue(name, out var value) && double.IsFinite(value)
                    ? value : throw new FormatException(UiText.Format("Simulator.UnsupportedFormulaVariableFormat", name));
                var a = Expression();
                double? b = Take(',') ? Expression() : null;
                Expect(')');
                return (name, b) switch
                {
                    ("floor", null) => Math.Floor(a), ("ceil", null) => Math.Ceiling(a),
                    ("abs", null) => Math.Abs(a), ("sqrt", null) => Math.Sqrt(a),
                    ("min", { } v) => Math.Min(a, v), ("max", { } v) => Math.Max(a, v),
                    _ => throw new FormatException(UiText.Format("Simulator.UnsupportedFormulaFunctionFormat", name))
                };
            }
            while (_position < text.Length && (char.IsDigit(text[_position]) || text[_position] == '.')) _position++;
            if (_position < text.Length && text[_position] is 'e' or 'E')
            {
                _position++;
                if (_position < text.Length && text[_position] is '+' or '-') _position++;
                while (_position < text.Length && char.IsDigit(text[_position])) _position++;
            }
            if (start == _position || !double.TryParse(text[start.._position], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var number))
                throw new FormatException(UiText.Format("Simulator.InvalidFormulaPositionFormat", _position));
            return number;
        }
        private void Skip() { while (_position < text.Length && char.IsWhiteSpace(text[_position])) _position++; }
        private bool Take(char token)
        {
            Skip();
            if (_position >= text.Length || text[_position] != token) return false;
            _position++; return true;
        }
        private void Expect(char token) { if (!Take(token)) throw new FormatException(UiText.Format("Simulator.ExpectedFormulaTokenFormat", token)); }
        public void ExpectEnd() { Skip(); if (_position != text.Length) throw new FormatException(UiText.Get("Simulator.UnexpectedFormulaContent")); }
    }
}
