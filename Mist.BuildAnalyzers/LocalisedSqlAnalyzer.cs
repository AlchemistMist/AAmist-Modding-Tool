// Author: AAmistAI
using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using MistCore.Db.Game.Editing;

namespace Mist.BuildAnalyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LocalisedSqlAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "MISTLOC001", "Use the Compact localisation writer",
        "Raw SQL write to '{0}'. Use GameDatabase.Text.{1} instead; do not open a separate SQLite connection.",
        "Mist Compact", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly Regex Tokens = new(
        @"--[^\r\n]*|/\*[\s\S]*?\*/|'(?:''|[^'])*'|""(?:""""|[^""])*""|`[^`]*`|\[[^\]]*\]|[A-Za-z_][A-Za-z_0-9]*|[^\s]",
        RegexOptions.CultureInvariant);

    private static readonly string[] SqlPrefixes = ["UPDATE", "INSERT", "DELETE", "REPLACE", "WITH", "SELECT", "PRAGMA", "BEGIN", "--", "/*"];

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Inspect,
            SyntaxKind.StringLiteralExpression, SyntaxKind.InterpolatedStringExpression, SyntaxKind.AddExpression);
    }

    private static void Inspect(SyntaxNodeAnalysisContext context)
    {
        var expression = (ExpressionSyntax)context.Node;
        // Analyse a concatenation as a whole rather than reporting two diagnostics on one SQL statement.
        if (expression.Parent is BinaryExpressionSyntax parent && parent.IsKind(SyntaxKind.AddExpression)) return;
        var sql = ReadSql(expression, context);
        if (sql is null || FindWrite(sql) is not { } write) return;

        var owner = context.SemanticModel.GetEnclosingSymbol(expression.SpanStart, context.CancellationToken)?.ContainingType;
        if (context.Compilation.AssemblyName == "MistCore"
            && owner?.ToDisplayString() == "MistCore.Db.Game.Editing.LocalisedTextWriter") return;
        var advice = write.Verb switch
        {
            "INSERT" or "REPLACE" => "AddField or InsertRecord",
            "DELETE" => "DeleteRecord to remove the owning source row",
            _ => "SaveTranslation (for a single language edit), or BeginBatch with SetTranslation/SetSource for a transaction"
        };
        context.ReportDiagnostic(Diagnostic.Create(Rule, expression.GetLocation(), write.Target, advice));
    }

    private static string? ReadSql(ExpressionSyntax expression, SyntaxNodeAnalysisContext context)
    {
        var constant = context.SemanticModel.GetConstantValue(expression, context.CancellationToken);
        if (constant.HasValue && constant.Value is string sql) return sql;
        if (expression is ParenthesizedExpressionSyntax group) return ReadSql(group.Expression, context);
        if (expression is BinaryExpressionSyntax { Left: var left, Right: var right } binary && binary.IsKind(SyntaxKind.AddExpression))
        {
            var a = ReadSql(left, context);
            var b = ReadSql(right, context);
            return a is null && b is null ? null : (a ?? "?") + (b ?? "?");
        }
        if (expression is not InterpolatedStringExpressionSyntax interpolation) return null;
        var result = new StringBuilder();
        foreach (var part in interpolation.Contents)
            if (part is InterpolatedStringTextSyntax text) result.Append(text.TextToken.ValueText);
            else if (part is InterpolationSyntax slot) result.Append(ReadSql(slot.Expression, context) ?? "?");
        return result.ToString();
    }

    private static (string Verb, string Target)? FindWrite(string sql)
    {
        var head = sql.TrimStart();
        if (head.Length < 6 || !SqlPrefixes.Any(prefix => head.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) return null;
        var statement = new List<string>();
        foreach (Match match in Tokens.Matches(sql))
        {
            var token = match.Value;
            if (token.StartsWith("--", StringComparison.Ordinal) || token.StartsWith("/*", StringComparison.Ordinal)) continue;
            if (token != ";") statement.Add(token);
            else
            {
                if (InspectStatement(statement) is { } violation) return violation;
                statement.Clear();
            }
        }
        return InspectStatement(statement);
    }

    private static (string Verb, string Target)? InspectStatement(List<string> tokens)
    {
        if (tokens.Count == 0) return null;
        var i = 0;
        if (Is(tokens[i], "WITH"))
        {
            var depth = 0;
            for (i++; i < tokens.Count; i++)
            {
                if (tokens[i] == "(") depth++;
                else if (tokens[i] == ")") depth--;
                else if (depth == 0 && IsWrite(tokens[i])) break;
                else if (depth == 0 && Is(tokens[i], "SELECT")) return null;
            }
            if (i == tokens.Count) return null;
        }

        var verb = tokens[i++].ToUpperInvariant();
        if (!IsWrite(verb)) return null;
        if (At(tokens, i, "OR")) i += 2;
        if (At(tokens, i, "INTO") || At(tokens, i, "FROM")) i++;
        if (i >= tokens.Count) return null;
        var table = Identifier(tokens[i++]);
        if (i + 1 < tokens.Count && tokens[i] == ".")
        {
            if (!Is(table, "main")) return null;
            table = Identifier(tokens[i + 1]);
            i += 2;
        }

        if (Is(table, "localized_texts")) return (verb, "localized_texts");
        var fields = LocalisedSchemaFields.Known.Where(pair => Is(pair.Table, table)).Select(pair => pair.Field).ToArray();
        if (fields.Length == 0) return null;
        if (verb != "UPDATE") return (verb, table);
        if (At(tokens, i, "AS")) i += 2;
        else if (i + 1 < tokens.Count && !At(tokens, i, "SET") && At(tokens, i + 1, "SET")) i++;
        if (!At(tokens, i++, "SET")) return null;

        while (i < tokens.Count)
        {
            var assignment = new List<string>();
            var depth = 0;
            for (; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token == "=" && depth == 0) break;
                if (token == "(") depth++;
                else if (token == ")") depth--;
                else if (token != ",") assignment.Add(Identifier(token));
            }
            if (i == tokens.Count) return null;
            var field = assignment.FirstOrDefault(value => Is(value, "id") || fields.Any(candidate => Is(candidate, value)));
            if (field is not null) return (verb, table + "." + field);

            depth = 0;
            for (i++; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token == "(") depth++;
                else if (token == ")") depth--;
                else if (depth == 0 && token == ",") { i++; break; }
                else if (depth == 0 && (Is(token, "WHERE") || Is(token, "RETURNING") || Is(token, "FROM"))) return null;
            }
        }
        return null;
    }

    private static bool At(List<string> tokens, int index, string word) => index < tokens.Count && Is(tokens[index], word);
    private static bool IsWrite(string word) => Is(word, "UPDATE") || Is(word, "INSERT") || Is(word, "DELETE") || Is(word, "REPLACE");
    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Identifier(string token) => token.Trim('"', '\x60', '[', ']');
}
