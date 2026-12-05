// Author: AAmistAI
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Mist.BuildAnalyzers;

namespace MistTests.Architecture;

public sealed class LocalisedSqlAnalyzerTests
{
    [Theory]
    [InlineData("UPDATE items SET name = $text WHERE id = $id", "items.name", "GameDatabase.Text.SaveTranslation")]
    [InlineData("UPDATE main.[items] AS i SET level=2, [description]=$text", "items.description", "GameDatabase.Text.SaveTranslation")]
    [InlineData("UPDATE items SET (level,name)=(2,$text)", "items.name", "GameDatabase.Text.SaveTranslation")]
    [InlineData("WITH selected AS (SELECT 1) UPDATE items SET name=$text", "items.name", "GameDatabase.Text.SaveTranslation")]
    [InlineData("UPDATE localized_texts SET fr=$text", "localized_texts", "GameDatabase.Text.SaveTranslation")]
    [InlineData("INSERT OR REPLACE INTO items(id,name) VALUES(1,'new')", "items", "InsertRecord")]
    [InlineData("DELETE FROM items WHERE id=1", "items", "DeleteRecord")]
    public async Task DirectWritePointsToTheSharedWriter(string sql, string target, string api)
    {
        var diagnostic = Assert.Single(await Analyse($"var sql = {SymbolDisplay.FormatLiteral(sql, quote: true)};"));
        Assert.Equal("MISTLOC001", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains(target, diagnostic.GetMessage());
        Assert.Contains(api, diagnostic.GetMessage());
    }

    [Fact]
    public async Task FindsBothInterpolatedAndConcatenatedSql()
    {
        var result = await Analyse("""
            var name = "New name";
            var sql1 = $"UPDATE items SET name={name}";
            var sql2 = "UPDATE items " + "SET " + "name=$text";
            """);
        Assert.Equal(2, result.Length);
        Assert.All(result, diagnostic => Assert.Equal("MISTLOC001", diagnostic.Id));
    }

    [Theory]
    [InlineData("SELECT name FROM items")]
    [InlineData("UPDATE items SET level=2 WHERE name='Test'")]
    [InlineData("UPDATE items SET level=CASE WHEN name='Test' THEN 2 ELSE 3 END")]
    [InlineData("UPDATE items SET level=2; SELECT 'UPDATE items SET name=$text'")]
    [InlineData("UPDATE npc_metadata SET name=$text")]
    public async Task OrdinarySqlRemainsAllowed(string sql)
        => Assert.Empty(await Analyse($"var sql = {SymbolDisplay.FormatLiteral(sql, quote: true)};"));

    private static Task<ImmutableArray<Diagnostic>> Analyse(string body)
    {
        var compilation = CSharpCompilation.Create("FutureModule",
            [CSharpSyntaxTree.ParseText("internal class Test { public void Write() { " + body + " } }", path: "FutureModule.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
        return compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new LocalisedSqlAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
    }
}
