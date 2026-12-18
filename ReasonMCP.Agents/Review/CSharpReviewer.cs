using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReasonMCP.Agents.Review
{
    /// <summary>
    /// Checks C# against Seraph's rules:
    ///   1. No captive dependencies in DI.
    ///   2. Immutability via explicit constructor injection.
    ///   3. Proper use of async/await.
    ///
    /// This reads the syntax tree only, so it works on fragments that cannot be compiled. It reports
    /// what it can prove from the code it was given and stays silent when a type is not shown.
    /// </summary>
    public static class CSharpReviewer
    {
        private enum Lifetime { Singleton, Scoped, Transient }

        private sealed record Registration(string Service, string Implementation, Lifetime Lifetime, LambdaExpressionSyntax? Factory, Source Source, SyntaxNode Node);

        private sealed record Source(string FileName, SyntaxNode Root);

        public static ReviewResult Review(IReadOnlyCollection<SourceFile> files)
        {
            var sources = files.Select(file => new Source(file.FileName, Parse(file.Content))).ToList();
            var registrations = sources.SelectMany(FindRegistrations).ToList();

            var findings = FindCaptiveDependencies(sources, registrations)
                .Concat(sources.SelectMany(source => FindMutableDependencies(source, registrations)))
                .Concat(sources.SelectMany(FindAsyncProblems))
                .DistinctBy(finding => (finding.FileName, finding.Line, finding.Problem))
                .OrderBy(finding => finding.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(finding => finding.Line)
                .ToList();

            return new ReviewResult(findings, files.Count, sources.Any(source => HasErrors(source.Root)));
        }

        /// <summary>A fragment such as a single method is only valid as a script, so try that too</summary>
        private static SyntaxNode Parse(string code)
        {
            var file = CSharpSyntaxTree.ParseText(code).GetRoot();
            if (!HasErrors(file))
                return file;

            var script = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(kind: SourceCodeKind.Script)).GetRoot();
            return HasErrors(script) ? file : script;
        }

        private static bool HasErrors(SyntaxNode root) =>
            root.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        // ---- Rule 1: captive dependencies -------------------------------------------------------

        private static IEnumerable<Registration> FindRegistrations(Source source)
        {
            foreach (var call in source.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (call.Expression is not MemberAccessExpressionSyntax { Name: var method })
                    continue;

                Lifetime? lifetime = method.Identifier.Text.Replace("TryAdd", "Add").Replace("Keyed", "") switch
                {
                    "AddSingleton" or "AddHostedService" => Lifetime.Singleton,
                    "AddScoped" or "AddDbContext" or "AddDbContextPool" => Lifetime.Scoped,
                    "AddTransient" => Lifetime.Transient,
                    _ => null
                };

                if (lifetime is null)
                    continue;

                var arguments = call.ArgumentList.Arguments.Select(argument => argument.Expression).ToList();
                var types = method is GenericNameSyntax generic
                    ? generic.TypeArgumentList.Arguments.Select(TypeName).ToList()
                    : arguments.OfType<TypeOfExpressionSyntax>().Select(type => TypeName(type.Type)).ToList();

                if (types.Count == 0)
                    continue;

                yield return new Registration(
                    types[0], types[^1], lifetime.Value,
                    method.Identifier.Text.Contains("DbContext") ? null : arguments.OfType<LambdaExpressionSyntax>().LastOrDefault(),
                    source, call
                );
            }
        }

        private static IEnumerable<ReviewFinding> FindCaptiveDependencies(List<Source> sources, List<Registration> registrations)
        {
            var classes = sources
                .SelectMany(source => source.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .GroupBy(type => type.Identifier.Text)
                .ToDictionary(group => group.Key, group => group.ToList());

            foreach (var singleton in registrations.Where(r => r.Lifetime == Lifetime.Singleton))
            {
                if (FindScoped(singleton, []) is { } path)
                {
                    yield return Finding(
                        ReviewRule.CaptiveDependency, singleton.Source, singleton.Node,
                        $"Singleton {singleton.Implementation} keeps scoped {string.Join(", through ", path.AsEnumerable().Reverse())}"
                    );
                }
            }

            //  Follows transient services too: they live as long as whatever holds them
            List<string>? FindScoped(Registration registration, HashSet<string> visited)
            {
                foreach (var dependency in Dependencies(registration))
                {
                    //  The last registration of a service is the one that is used
                    if (registrations.LastOrDefault(r => r.Service == dependency) is not { } found || !visited.Add(dependency))
                        continue;

                    if (found.Lifetime == Lifetime.Scoped)
                        return [dependency];

                    if (found.Lifetime == Lifetime.Transient && FindScoped(found, visited) is { } path)
                        return [dependency, .. path];
                }

                return null;
            }

            IEnumerable<string> Dependencies(Registration registration)
            {
                if (registration.Factory is { } factory)
                {
                    //  Only services resolved from the factory's own provider, not from a scope it creates
                    var provider = factory switch
                    {
                        SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.Text,
                        ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: [var first, ..] } => first.Identifier.Text,
                        _ => null
                    };

                    return factory.DescendantNodes()
                        .OfType<MemberAccessExpressionSyntax>()
                        .Where(access => access.Expression is IdentifierNameSyntax name && name.Identifier.Text == provider
                            && access.Name is GenericNameSyntax { Identifier.Text: "GetRequiredService" or "GetService" })
                        .Select(access => TypeName(((GenericNameSyntax)access.Name).TypeArgumentList.Arguments[0]));
                }

                //  Two classes with one name cannot be told apart here, so say nothing about them
                if (!classes.TryGetValue(registration.Implementation, out var found)
                    || found.Count(type => !type.Modifiers.Any(SyntaxKind.PartialKeyword)) > 1)
                    return [];

                return found.SelectMany(ConstructorParameters)
                    .Where(parameter => parameter.Type is not null)
                    .Select(parameter => TypeName(parameter.Type!));
            }
        }

        // ---- Rule 2: constructor injection and immutability --------------------------------------

        private static IEnumerable<ReviewFinding> FindMutableDependencies(Source source, List<Registration> registrations)
        {
            var registered = registrations.Select(r => r.Service).ToHashSet();

            foreach (var type in source.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                foreach (var property in type.Members.OfType<PropertyDeclarationSyntax>())
                {
                    var settable = property.AccessorList?.Accessors.Any(accessor =>
                        accessor.IsKind(SyntaxKind.SetAccessorDeclaration) && accessor.Modifiers.Count == 0) == true;

                    //  Blazor can only inject into a settable property
                    var injected = property.AttributeLists.SelectMany(list => list.Attributes)
                        .Any(attribute => attribute.Name.ToString() is "Inject" or "Parameter" or "CascadingParameter");

                    if (settable && !injected
                        && type is ClassDeclarationSyntax
                        && !property.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.StaticKeyword))
                        && IsService(property.Type))
                    {
                        yield return Finding(
                            ReviewRule.MutableDependency, source, property,
                            $"{type.Identifier.Text}.{property.Identifier.Text} ({property.Type}) has a public setter"
                        );
                    }
                }

                foreach (var field in type.Members.OfType<FieldDeclarationSyntax>().Where(f =>
                    !f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword) || m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword))))
                {
                    foreach (var variable in field.Declaration.Variables.Where(v => IsSetFromConstructorParameter(type, v.Identifier.Text)))
                    {
                        if (IsService(field.Declaration.Type))
                        {
                            yield return Finding(
                                ReviewRule.MutableDependency, source, field,
                                $"{type.Identifier.Text}.{variable.Identifier.Text} ({field.Declaration.Type}) is injected but not readonly"
                            );
                        }
                    }
                }
            }

            bool IsService(TypeSyntax type)
            {
                var name = TypeName(type);

                return registered.Contains(name)
                    || (name.Length > 2 && name[0] == 'I' && char.IsUpper(name[1]) && char.IsLower(name[2]) && !DataInterfaces.Contains(name));
            }
        }

        //  Interfaces that usually carry data, not behavior
        private static readonly HashSet<string> DataInterfaces =
        [
            "IEnumerable", "IAsyncEnumerable", "ICollection", "IList", "IDictionary", "ISet", "IReadOnlyCollection",
            "IReadOnlyList", "IReadOnlyDictionary", "IReadOnlySet", "IQueryable", "IFormFile", "IFormFileCollection",
            "IDisposable", "IAsyncDisposable", "IComparable", "IEquatable", "IResult", "IActionResult"
        ];

        private static bool IsSetFromConstructorParameter(TypeDeclarationSyntax type, string field)
        {
            var assignments = type.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(assignment => FieldName(assignment.Left) == field).ToList();

            //  A field that other methods also set is state, not just an injected dependency
            return assignments.Count > 0 && assignments.All(assignment =>
                assignment.Right is IdentifierNameSyntax value
                && assignment.FirstAncestorOrSelf<ConstructorDeclarationSyntax>() is { } constructor
                && constructor.ParameterList.Parameters.Any(parameter => parameter.Identifier.Text == value.Identifier.Text));

            static string? FieldName(ExpressionSyntax expression) => expression switch
            {
                IdentifierNameSyntax name => name.Identifier.Text,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } member => member.Name.Identifier.Text,
                _ => null
            };
        }

        // ---- Rule 3: async and await --------------------------------------------------------------

        private static IEnumerable<ReviewFinding> FindAsyncProblems(Source source)
        {
            foreach (var node in source.Root.DescendantNodes())
            {
                switch (node)
                {
                    case MethodDeclarationSyntax method
                        when IsAsyncVoid(method.Modifiers, method.ReturnType)
                            && !method.Modifiers.Any(SyntaxKind.OverrideKeyword)
                            && !IsEventHandler(method.ParameterList):
                        yield return Finding(ReviewRule.AsyncVoid, source, method, $"{method.Identifier.Text} is async void");
                        break;

                    case LocalFunctionStatementSyntax function
                        when IsAsyncVoid(function.Modifiers, function.ReturnType) && !IsEventHandler(function.ParameterList):
                        yield return Finding(ReviewRule.AsyncVoid, source, function, $"{function.Identifier.Text} is async void");
                        break;

                    case MemberAccessExpressionSyntax { Name.Identifier.Text: "Result" } access
                        when access.Parent is not InvocationExpressionSyntax && IsUnfinishedTask(access.Expression):
                        yield return Finding(ReviewRule.BlockingCall, source, access, $"{Short(access.Expression)} is read with .Result");
                        break;

                    case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "Wait" } access }
                        when IsUnfinishedTask(access.Expression):
                        yield return Finding(ReviewRule.BlockingCall, source, access, $"{Short(access.Expression)} is waited for with .Wait()");
                        break;

                    case InvocationExpressionSyntax
                    {
                        Expression: MemberAccessExpressionSyntax
                        {
                            Name.Identifier.Text: "GetResult",
                            Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetAwaiter" } awaiter }
                        }
                    } call:
                        yield return Finding(ReviewRule.BlockingCall, source, call, $"{Short(awaiter.Expression)} is read with .GetAwaiter().GetResult()");
                        break;

                    case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "Task" }, Name.Identifier.Text: "WaitAll" or "WaitAny" } wait }:
                        yield return Finding(ReviewRule.BlockingCall, source, wait, $"Task.{wait.Name} blocks the thread");
                        break;

                    case ExpressionStatementSyntax statement when StartedCall(statement.Expression) is { } started && IsAsyncCall(started):
                        yield return Finding(ReviewRule.MissingAwait, source, statement, $"{Short(started)} is started but not awaited");
                        break;
                }
            }
        }

        private static bool IsAsyncVoid(SyntaxTokenList modifiers, TypeSyntax returnType) =>
            modifiers.Any(SyntaxKind.AsyncKeyword)
            && returnType is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword };

        /// <summary>UI frameworks require async void for handlers such as (object sender, EventArgs e)</summary>
        private static bool IsEventHandler(ParameterListSyntax parameters) =>
            parameters.Parameters is [var sender, var args]
            && sender.Type?.ToString().TrimEnd('?') is "object" or "Object"
            && args.Type is not null && TypeName(args.Type).EndsWith("Args", StringComparison.Ordinal);

        /// <summary>
        /// Many types have a property called Result, so only report what is clearly a task:
        /// a call to an ...Async method, or a variable or parameter that holds one.
        /// </summary>
        private static bool IsUnfinishedTask(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax inner:
                    return IsUnfinishedTask(inner.Expression);

                case InvocationExpressionSyntax call:
                    return IsAsyncCall(call);

                case IdentifierNameSyntax name when Scope(name) is { } scope:
                    var text = name.Identifier.Text;

                    var isTask = scope.DescendantNodes().Any(node => node switch
                    {
                        ParameterSyntax parameter => parameter.Identifier.Text == text && IsTaskType(parameter.Type),
                        VariableDeclaratorSyntax variable => variable.Identifier.Text == text
                            && (IsTaskType((variable.Parent as VariableDeclarationSyntax)?.Type)
                                || (variable.Initializer?.Value is InvocationExpressionSyntax call && IsAsyncCall(call))),
                        _ => false
                    });

                    //  Reading .Result is fine once the task is known to have finished
                    return isTask && !scope.DescendantNodes().OfType<AwaitExpressionSyntax>().Any(wait =>
                        wait.SpanStart < name.SpanStart
                        && wait.DescendantNodes().OfType<IdentifierNameSyntax>().Any(used => used.Identifier.Text == text));

                default:
                    return false;
            }

            static SyntaxNode? Scope(SyntaxNode node) =>
                node.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or CompilationUnitSyntax);

            static bool IsTaskType(TypeSyntax? type) => type is not null && TypeName(type) is "Task" or "ValueTask";
        }

        /// <summary>The call in "SaveAsync();" or "_db?.SaveAsync();"</summary>
        private static InvocationExpressionSyntax? StartedCall(ExpressionSyntax expression) => expression switch
        {
            InvocationExpressionSyntax call => call,
            ConditionalAccessExpressionSyntax conditional => StartedCall(conditional.WhenNotNull),
            _ => null
        };

        private static bool IsAsyncCall(InvocationExpressionSyntax call)
        {
            var name = MethodName(call);

            return name == "ConfigureAwait"
                ? call.Expression is MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax inner } && IsAsyncCall(inner)
                : name.Length > 5 && name.EndsWith("Async", StringComparison.Ordinal);
        }

        // ---- Helpers --------------------------------------------------------------------------------

        private static string MethodName(InvocationExpressionSyntax call) => call.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
            SimpleNameSyntax name => name.Identifier.Text,
            _ => string.Empty
        };

        private static IEnumerable<ParameterSyntax> ConstructorParameters(TypeDeclarationSyntax type) =>
            (type.ParameterList?.Parameters ?? [])
                .Concat(type.Members.OfType<ConstructorDeclarationSyntax>().SelectMany(constructor => constructor.ParameterList.Parameters));

        /// <summary>The name without its namespace or nullable mark. Other generic types stay distinct, as in "IRepository&lt;Order&gt;".</summary>
        private static string TypeName(TypeSyntax type) => type switch
        {
            NullableTypeSyntax nullable => TypeName(nullable.ElementType),
            QualifiedNameSyntax qualified => TypeName(qualified.Right),
            AliasQualifiedNameSyntax alias => TypeName(alias.Name),
            GenericNameSyntax generic when generic.Identifier.Text is "Task" or "ValueTask" || DataInterfaces.Contains(generic.Identifier.Text) =>
                generic.Identifier.Text,
            _ => type.ToString().Replace(" ", string.Empty)
        };

        private static ReviewFinding Finding(ReviewRule rule, Source source, SyntaxNode node, string problem) =>
            new(rule, source.FileName, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1, problem, Short(node, 300));

        private static string Short(SyntaxNode node, int length = 80)
        {
            var text = string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return text.Length <= length ? text : text[..length] + "...";
        }
    }
}
