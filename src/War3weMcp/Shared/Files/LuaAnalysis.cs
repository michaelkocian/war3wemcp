using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace War3weMcp.Shared.Files;

/// <summary>One problem found in a Lua script: 1-based line, a message, and "syntax" or "load_order".</summary>
public sealed record LuaProblem(int Line, string Message, string Kind = "syntax");

/// <summary>A script by name, as it runs in the merged map script.</summary>
public sealed record LuaSource(string Name, string Code);

/// <summary>
/// Lua checks with a real Lua 5.3 parser (Loretta; Warcraft III runs Lua 5.3, so integer division,
/// bitwise operators and goto parse as in game).
/// <para>
/// <see cref="CheckSyntax"/> reports the parser's errors. <see cref="CheckLoadOrder"/> follows the
/// scripts in the order they are merged into war3map.lua and flags code that runs while the map
/// script loads (outside function bodies) and calls or indexes a global the map's scripts assign
/// only later — "attempt to index a nil value" at load time, which makes the map silently fail to
/// load. Globals the map never assigns at load time (natives, Blizzard.j functions) are not
/// judged, and plain value reads (local old = InitBlizzard, the hook idiom) are allowed.
/// </para>
/// </summary>
public static class LuaAnalysis
{
    private static readonly LuaParseOptions ParseOptions = new(LuaSyntaxOptions.Lua53);

    public static List<LuaProblem> CheckSyntax(string code) => GetSyntaxProblems(Parse(code));

    private static SyntaxTree Parse(string code) => LuaSyntaxTree.ParseText(code, ParseOptions);

    /// <summary>
    /// The parser's errors. A missing "end" is reported where the parser gave up (often the end of
    /// the file), so the message also names the line of the block it would close.
    /// </summary>
    private static List<LuaProblem> GetSyntaxProblems(SyntaxTree tree)
    {
        var missingTokens = tree.GetRoot().DescendantTokens().Where(token => token.IsMissing && token.Parent is not null).ToList();
        return tree.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic =>
            {
                var line = diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1;
                var message = diagnostic.GetMessage();
                var missing = missingTokens.FirstOrDefault(token => Math.Abs(token.Span.Start - diagnostic.Location.SourceSpan.Start) <= 1);
                if (missing.Parent is { } block && LineOf(block) < line)
                {
                    message += $" (to close the block that starts on line {LineOf(block)})";
                }
                return new LuaProblem(line, message);
            })
            .Distinct()                                          // the parser repeats "Invalid statement" per token
            .Take(20)
            .ToList();
    }

    private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    /// <summary>
    /// Syntax errors of every script, then load-order problems across them (scripts with syntax
    /// errors are left out of the order check). Returns (script name, problem) pairs in script order.
    /// </summary>
    public static List<(string Script, LuaProblem Problem)> Check(IReadOnlyList<LuaSource> sources)
    {
        var problems = new List<(string, LuaProblem)>();
        var parsed = new List<(LuaSource Source, List<Access> Accesses)>();
        foreach (var source in sources)
        {
            var tree = Parse(source.Code);
            var syntaxProblems = GetSyntaxProblems(tree);
            problems.AddRange(syntaxProblems.Select(problem => (source.Name, problem)));
            if (syntaxProblems.Count == 0)
            {
                var collector = new AccessCollector(new Script([tree]));
                collector.Visit(tree.GetRoot());
                parsed.Add((source, collector.Accesses));
            }
        }
        problems.AddRange(CheckLoadOrder(parsed));
        return problems;
    }

    private static IEnumerable<(string, LuaProblem)> CheckLoadOrder(List<(LuaSource Source, List<Access> Accesses)> scripts)
    {
        // where each global path is first assigned at load time: (script index, line)
        var firstWrites = new Dictionary<string, (int Script, int Line)>();
        for (var index = 0; index < scripts.Count; index++)
        {
            foreach (var write in scripts[index].Accesses.Where(access => access.Kind == AccessKind.Write))
            {
                firstWrites.TryAdd(write.Path, (index, write.Line));
            }
        }
        var written = new HashSet<string>();
        for (var index = 0; index < scripts.Count; index++)
        {
            var reported = new HashSet<string>();
            foreach (var access in scripts[index].Accesses)
            {
                if (access.Kind == AccessKind.Write)
                {
                    written.Add(access.Path);
                    continue;
                }
                if (written.Contains(access.Path) || access.ExemptPath == access.Path || !firstWrites.TryGetValue(access.Path, out var first)
                    || reported.Any(path => access.Path == path || access.Path.StartsWith(path + ".", StringComparison.Ordinal)))
                {
                    continue;                                    // "A.b" is not reported again once "A" was
                }
                reported.Add(access.Path);
                var verb = access.Kind == AccessKind.Call ? "called" : "indexed";
                var where = first.Script == index ? $"later in this script (line {first.Line})" : $"in '{scripts[first.Script].Source.Name}', which runs later";
                yield return (scripts[index].Source.Name, new LuaProblem(access.Line,
                    $"'{access.Path}' is {verb} while the map script loads, but it is first assigned {where}: it is still nil here. "
                    + "Move the defining script earlier (move_lua_script) or defer this code to an init function.", "load_order"));
            }
        }
    }

    private enum AccessKind { Write, Index, Call }

    /// <param name="ExemptPath">A path the same statement assigns ("X = X or {}"): reading it first is the idiom, not a bug.</param>
    private sealed record Access(AccessKind Kind, string Path, int Line, string? ExemptPath = null);

    /// <summary>Collects load-time accesses of global paths ("A", "A.b") in source order; function bodies are skipped.</summary>
    private sealed class AccessCollector(Script script) : LuaSyntaxWalker(SyntaxWalkerDepth.Node)
    {
        public List<Access> Accesses { get; } = [];
        private HashSet<string> exempt = [];

        // function bodies run later, not while the script loads
        public override void VisitAnonymousFunctionExpression(AnonymousFunctionExpressionSyntax node) { }
        public override void VisitLocalFunctionDeclarationStatement(LocalFunctionDeclarationStatementSyntax node) { }

        public override void VisitFunctionDeclarationStatement(FunctionDeclarationStatementSyntax node)
        {
            var line = LineOf(node);
            switch (node.Name)
            {
                case SimpleFunctionNameSyntax simple when IsGlobal(simple):
                    Accesses.Add(new Access(AccessKind.Write, simple.Name.Text, line));
                    break;
                case MemberFunctionNameSyntax member when GetFunctionNamePath(member.BaseName) is { } basePath:
                    AddIndexes(basePath, line, includeLast: true);
                    Accesses.Add(new Access(AccessKind.Write, basePath + "." + member.Name.Text, line));
                    break;
                case MethodFunctionNameSyntax method when GetFunctionNamePath(method.BaseName) is { } basePath:
                    AddIndexes(basePath, line, includeLast: true);
                    Accesses.Add(new Access(AccessKind.Write, basePath + "." + method.Name.Text, line));
                    break;
            }
        }

        public override void VisitAssignmentStatement(AssignmentStatementSyntax node)
        {
            var targets = node.Variables.Select(GetPath).ToList();
            var previous = exempt;
            exempt = [.. targets.OfType<string>()];
            Visit(node.EqualsValues);                            // the values are read before anything is assigned
            exempt = previous;
            var line = LineOf(node);
            for (var index = 0; index < node.Variables.Count; index++)
            {
                var variable = node.Variables[index];
                if (targets[index] is { } path)
                {
                    AddIndexes(path, line, includeLast: false);
                    Accesses.Add(new Access(AccessKind.Write, path, line));
                    if (index < node.EqualsValues.Values.Count && node.EqualsValues.Values[index] is TableConstructorExpressionSyntax table)
                    {
                        foreach (var field in table.Fields.OfType<IdentifierKeyedTableFieldSyntax>())
                        {
                            Accesses.Add(new Access(AccessKind.Write, path + "." + field.Identifier.Text, line));
                        }
                    }
                }
                else
                {
                    Visit(variable);                             // t[i] = v: t and i are read
                }
            }
        }

        public override void VisitFunctionCallExpression(FunctionCallExpressionSyntax node)
        {
            if (GetPath(node.Expression) is { } path)
            {
                AddIndexes(path, LineOf(node), includeLast: false);
                Accesses.Add(new Access(AccessKind.Call, path, LineOf(node), Exempt(path)));
            }
            else
            {
                Visit(node.Expression);
            }
            Visit(node.Argument);
        }

        public override void VisitMethodCallExpression(MethodCallExpressionSyntax node)
        {
            if (GetPath(node.Expression) is { } path)
            {
                AddIndexes(path, LineOf(node), includeLast: true);
            }
            else
            {
                Visit(node.Expression);
            }
            Visit(node.Argument);
        }

        public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (GetPath(node) is { } path)
            {
                AddIndexes(path, LineOf(node), includeLast: false);
            }
            else
            {
                Visit(node.Expression);
            }
        }

        public override void VisitElementAccessExpression(ElementAccessExpressionSyntax node)
        {
            if (GetPath(node.Expression) is { } path)
            {
                AddIndexes(path, LineOf(node), includeLast: true);
            }
            else
            {
                Visit(node.Expression);
            }
            Visit(node.KeyExpression);
        }

        /// <summary>Records that every prefix of <paramref name="path"/> (and the path itself if <paramref name="includeLast"/>) is indexed.</summary>
        private void AddIndexes(string path, int line, bool includeLast)
        {
            var parts = path.Split('.');
            for (var count = 1; count <= parts.Length - (includeLast ? 0 : 1); count++)
            {
                var prefix = string.Join('.', parts.Take(count));
                Accesses.Add(new Access(AccessKind.Index, prefix, line, Exempt(prefix)));
            }
        }

        private string? Exempt(string path) => exempt.Contains(path) ? path : null;

        /// <summary>"A.b.c" for a chain of names rooted at a global, else null.</summary>
        private string? GetPath(SyntaxNode node) => node switch
        {
            IdentifierNameSyntax identifier => IsGlobal(identifier) ? identifier.Name : null,
            MemberAccessExpressionSyntax member when GetPath(member.Expression) is { } basePath => basePath + "." + member.MemberName.Text,
            ParenthesizedExpressionSyntax parenthesized => GetPath(parenthesized.Expression),
            _ => null,
        };

        private string? GetFunctionNamePath(FunctionNameSyntax name) => name switch
        {
            SimpleFunctionNameSyntax simple => IsGlobal(simple) ? simple.Name.Text : null,
            MemberFunctionNameSyntax member when GetFunctionNamePath(member.BaseName) is { } basePath => basePath + "." + member.Name.Text,
            _ => null,
        };

        private bool IsGlobal(SyntaxNode node) => script.GetVariable(node) is not { } variable || variable.Kind == VariableKind.Global;
    }
}
