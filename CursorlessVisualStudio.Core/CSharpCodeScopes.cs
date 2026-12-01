using System.Collections.Generic;
using System.Linq;
using CursorlessVisualStudio.Core.Engine;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace CursorlessVisualStudio.Core
{
    /// <summary>
    /// C# code scopes ("funk", "arg", "state", ...) from a Roslyn syntax tree, reproducing what
    /// Cursorless's tree-sitter query for C# (resources/queries/csharp.scm, MIT licence, Copyright
    /// (c) 2021 Brandon Virgil Rule) captures. Each section below names the query pattern it ports.
    /// </summary>
    public static class CSharpCodeScopes
    {
        public static readonly IReadOnlyCollection<string> SupportedScopeTypes = new[]
        {
            "statement", "ifStatement", "branch", "condition", "name", "value", "type", "class", "namedFunction",
            "interior", "string", "textFragment", "comment", "anonymousFunction", "attribute", "functionCall",
            "functionCallee", "map", "list", "collectionKey", "collectionItem", "argumentOrParameter", "argumentList",
            "disqualifyDelimiter",
        };

        public static CodeScopes Create(SyntaxTree tree, TextDocument document)
        {
            var builder = new Builder(document);
            builder.Visit(tree.GetRoot());
            return new CodeScopes(SupportedScopeTypes, builder.Scopes, builder.Iterations);
        }

        private sealed class Builder
        {
            private static readonly string[] DocumentIteration = { "statement", "name", "value", "type", "class", "namedFunction" };
            private static readonly string[] BlockIteration = { "statement", "name", "value", "type" };
            private static readonly string[] ClassIteration = { "class", "statement", "name", "value", "type", "namedFunction" };
            private static readonly string[] InterfaceIteration = { "statement", "name", "type" };

            private readonly TextDocument document;

            public Builder(TextDocument document) => this.document = document;

            public List<ScopeCapture> Scopes { get; } = new List<ScopeCapture>();
            public List<IterationCapture> Iterations { get; } = new List<IterationCapture>();

            private Range R(TextSpan span) => new Range(document.PositionAt(span.Start), document.PositionAt(span.End));
            private Range R(SyntaxNode node) => R(node.Span);
            private Range R(SyntaxToken token) => R(token.Span);
            private Range Between(SyntaxToken open, SyntaxToken close) => new Range(document.PositionAt(open.Span.End), document.PositionAt(close.SpanStart));
            private Range From(int start, int end) => new Range(document.PositionAt(start), document.PositionAt(end));

            private void Add(string scopeType, Range content, Range? domain = null, Range? removal = null, Range? leading = null,
                Range? trailing = null, string? insertionDelimiter = null) =>
                Scopes.Add(new ScopeCapture(scopeType, content, domain, removal, leading, trailing, insertionDelimiter: insertionDelimiter));

            private void Iterate(IEnumerable<string> scopeTypes, Range content, Range? domain = null)
            {
                foreach (var scopeType in scopeTypes) Iterations.Add(new IterationCapture(scopeType, content, domain));
            }

            private bool IsSingleLine(SyntaxNode node) => R(node).Start.Line == R(node).End.Line;

            public void Visit(SyntaxNode root)
            {
                // (compilation_unit) @G_statement_name_value_type_class_namedFunction.iteration (#document-range!)
                Iterate(DocumentIteration, Documents.Whole(document));
                foreach (var node in root.DescendantNodes(descendIntoTrivia: false)) VisitNode(node);
                VisitTokens(root);
                VisitComments(root);
            }

            private void VisitNode(SyntaxNode node)
            {
                if (IsStatement(node)) Add("statement", R(node));
                Interior(node);

                switch (node)
                {
                    case BlockSyntax block:
                        // (block "{" @G_statement_name_value_type.iteration.start.endOf "}" ...)
                        Iterate(BlockIteration, Between(block.OpenBraceToken, block.CloseBraceToken));
                        break;
                    case IfStatementSyntax ifStatement:
                        If(ifStatement);
                        break;
                    case TryStatementSyntax tryStatement:
                        // (try_statement body: (_) @branch.end.endOf) @branch.start.startOf; (try_statement) @branch.iteration
                        Add("branch", From(tryStatement.SpanStart, tryStatement.Block.Span.End));
                        Iterate(new[] { "branch" }, R(tryStatement));
                        break;
                    case CatchClauseSyntax catchClause:
                        Add("branch", R(catchClause));
                        break;
                    case FinallyClauseSyntax finallyClause:
                        Add("branch", R(finallyClause));
                        break;
                    case ForEachStatementSyntax forEach:
                        // (for_each_statement left: (_) @name right: (_) @value) @_.domain
                        Add("name", R(forEach.Identifier), R(forEach));
                        Add("value", R(forEach.Expression), R(forEach));
                        Add("type", R(forEach.Type), R(forEach));
                        break;
                    case ConditionalExpressionSyntax conditional:
                        Add("condition", R(conditional.Condition), R(conditional));
                        Add("branch", R(conditional.WhenTrue));
                        Add("branch", R(conditional.WhenFalse));
                        Iterate(new[] { "branch" }, R(conditional));
                        break;
                    case ClassDeclarationSyntax classDeclaration:
                        Add("name", R(classDeclaration.Identifier), R(classDeclaration));
                        Add("class", R(classDeclaration), R(classDeclaration));
                        Add("type", R(classDeclaration), R(classDeclaration));
                        Iterate(ClassIteration, Between(classDeclaration.OpenBraceToken, classDeclaration.CloseBraceToken));
                        break;
                    case InterfaceDeclarationSyntax interfaceDeclaration:
                        Add("type", R(interfaceDeclaration));
                        Name(interfaceDeclaration.Identifier, interfaceDeclaration);
                        Iterate(InterfaceIteration, Between(interfaceDeclaration.OpenBraceToken, interfaceDeclaration.CloseBraceToken));
                        break;
                    case StructDeclarationSyntax structDeclaration:
                        Name(structDeclaration.Identifier, structDeclaration);
                        break;
                    case RecordDeclarationSyntax recordDeclaration:
                        Name(recordDeclaration.Identifier, recordDeclaration);
                        break;
                    case EnumDeclarationSyntax enumDeclaration:
                        // (enum_declaration body: (_ "{" @G_name_value.iteration ...)) @type
                        Add("type", R(enumDeclaration));
                        Name(enumDeclaration.Identifier, enumDeclaration);
                        Iterate(new[] { "name", "value" }, Between(enumDeclaration.OpenBraceToken, enumDeclaration.CloseBraceToken));
                        break;
                    case EnumMemberDeclarationSyntax member when member.EqualsValue != null:
                        // (enum_member_declaration name: (_) @name @value.leading.endOf value: (_) @value @name.trailing.startOf) @_.domain
                        Add("name", R(member.Identifier), R(member), trailing: From(member.Identifier.Span.End, member.EqualsValue.Value.SpanStart));
                        Add("value", R(member.EqualsValue.Value), R(member), leading: From(member.Identifier.Span.End, member.EqualsValue.Value.SpanStart));
                        break;
                    case LambdaExpressionSyntax lambda:
                        Add("anonymousFunction", R(lambda));
                        if (lambda.ExpressionBody != null && !(lambda.ExpressionBody is InitializerExpressionSyntax))
                            Add("value", R(lambda.ExpressionBody), R(lambda));
                        break;
                    case ReturnStatementSyntax returnStatement when returnStatement.Expression != null:
                        Add("value", R(returnStatement.Expression), R(returnStatement));
                        break;
                    case YieldStatementSyntax yieldStatement when yieldStatement.Expression != null:
                        Add("value", R(yieldStatement.Expression), R(yieldStatement));
                        break;
                    case ThrowStatementSyntax throwStatement when throwStatement.Expression != null:
                        Add("value", R(throwStatement.Expression), R(throwStatement));
                        break;
                    case AttributeSyntax attribute:
                        Add("attribute", R(attribute));
                        break;
                    case DelegateDeclarationSyntax delegateDeclaration:
                        NamedFunction(delegateDeclaration, delegateDeclaration.Identifier);
                        Type(delegateDeclaration.ReturnType, delegateDeclaration);
                        break;
                    case LocalFunctionStatementSyntax localFunction:
                        NamedFunction(localFunction, localFunction.Identifier);
                        Type(localFunction.ReturnType, localFunction);
                        break;
                    case MethodDeclarationSyntax method:
                        NamedFunction(method, method.Identifier);
                        Type(method.ReturnType, method);
                        break;
                    case ConstructorDeclarationSyntax constructor:
                        NamedFunction(constructor, constructor.Identifier);
                        break;
                    case InvocationExpressionSyntax invocation:
                        Add("functionCall", R(invocation));
                        Add("functionCallee", R(invocation.Expression), R(invocation));
                        break;
                    case ObjectCreationExpressionSyntax creation:
                        Add("functionCall", R(creation));
                        Add("functionCallee", From(creation.NewKeyword.SpanStart, creation.Type.Span.End), R(creation));
                        Type(creation.Type, creation);
                        if (creation.Initializer != null)
                        {
                            Add("map", R(creation.Initializer));
                            Add("list", R(creation.Initializer));
                        }
                        break;
                    case ImplicitObjectCreationExpressionSyntax implicitCreation when implicitCreation.Initializer != null:
                        Add("map", R(implicitCreation.Initializer));
                        break;
                    case ArrayCreationExpressionSyntax array when array.Initializer != null:
                        Add("list", R(array.Initializer));
                        break;
                    case ImplicitArrayCreationExpressionSyntax implicitArray:
                        Add("list", R(implicitArray.Initializer));
                        break;
                    case StackAllocArrayCreationExpressionSyntax stackAlloc when stackAlloc.Initializer != null:
                        Add("list", R(stackAlloc.Initializer));
                        break;
                    case ImplicitStackAllocArrayCreationExpressionSyntax implicitStackAlloc:
                        Add("list", R(implicitStackAlloc.Initializer));
                        break;
                    case InitializerExpressionSyntax initializer:
                        Iterate(new[] { "collectionKey", "value" }, Between(initializer.OpenBraceToken, initializer.CloseBraceToken));
                        break;
                    case SwitchStatementSyntax switchStatement:
                        Add("value", R(switchStatement.Expression), R(switchStatement));
                        Iterate(new[] { "branch", "condition" }, Between(switchStatement.OpenBraceToken, switchStatement.CloseBraceToken));
                        break;
                    case SwitchSectionSyntax section:
                        SwitchSection(section);
                        break;
                    case ForStatementSyntax forStatement when forStatement.Condition != null:
                        Add("condition", R(forStatement.Condition), R(forStatement));
                        break;
                    case WhileStatementSyntax whileStatement:
                        Add("condition", R(whileStatement.Condition), R(whileStatement));
                        break;
                    case DoStatementSyntax doStatement:
                        Add("condition", R(doStatement.Condition), R(doStatement));
                        break;
                    case VariableDeclarationSyntax declaration:
                        VariableDeclaration(declaration);
                        break;
                    case AssignmentExpressionSyntax assignment:
                        Assignment(assignment);
                        break;
                    case NamespaceDeclarationSyntax namespaceDeclaration:
                        Name(namespaceDeclaration.Name, namespaceDeclaration);
                        break;
                    case FileScopedNamespaceDeclarationSyntax fileScoped:
                        Name(fileScoped.Name, fileScoped);
                        break;
                    case PropertyDeclarationSyntax property:
                        Name(property.Identifier, property);
                        Type(property.Type, property);
                        break;
                    case EventDeclarationSyntax eventDeclaration:
                        Name(eventDeclaration.Identifier, eventDeclaration);
                        Type(eventDeclaration.Type, eventDeclaration);
                        break;
                    case IndexerDeclarationSyntax indexer:
                        Type(indexer.Type, indexer);
                        break;
                    case OperatorDeclarationSyntax operatorDeclaration:
                        Type(operatorDeclaration.ReturnType, operatorDeclaration);
                        break;
                    case ConversionOperatorDeclarationSyntax conversion:
                        Type(conversion.Type, conversion);
                        break;
                    case TypeParameterSyntax typeParameter:
                        Name(typeParameter.Identifier, typeParameter);
                        break;
                    case ParameterSyntax parameter:
                        Parameter(parameter);
                        break;
                    case CastExpressionSyntax cast:
                        // (cast_expression "(" @type.removal.start type: (_) @type ")" @type.removal.end) @type.domain
                        Add("type", R(cast.Type), R(cast), removal: From(cast.OpenParenToken.SpanStart, cast.CloseParenToken.Span.End));
                        break;
                    case DeclarationExpressionSyntax declarationExpression:
                        Type(declarationExpression.Type, declarationExpression);
                        break;
                    case TypeArgumentListSyntax typeArguments:
                        TypeArguments(typeArguments);
                        break;
                    case ArgumentListSyntax arguments:
                        Items(arguments.Arguments, arguments);
                        ArgumentList(arguments.OpenParenToken, arguments.CloseParenToken, arguments.Arguments.Count == 0, arguments);
                        break;
                    case ParameterListSyntax parameters:
                        Items(parameters.Parameters, parameters);
                        ArgumentList(parameters.OpenParenToken, parameters.CloseParenToken, parameters.Parameters.Count == 0, parameters);
                        Iterate(new[] { "name", "value", "type" }, Between(parameters.OpenParenToken, parameters.CloseParenToken));
                        break;
                    case ArgumentSyntax argument when argument.NameColon != null:
                        // (argument (name_colon (_) @name @value.leading.endOf) (_) @value @name.trailing.startOf) @_.domain
                        var nameEnd = argument.NameColon.Name.Span.End;
                        Add("name", R(argument.NameColon.Name), R(argument), trailing: From(nameEnd, argument.Expression.SpanStart));
                        Add("value", R(argument.Expression), R(argument), leading: From(nameEnd, argument.Expression.SpanStart));
                        break;
                    case UsingDirectiveSyntax usingDirective when usingDirective.Alias != null:
                        UsingAlias(usingDirective);
                        break;
                    case UsingStatementSyntax usingStatement when usingStatement.Declaration != null:
                        UsingStatement(usingStatement);
                        break;
                    case CatchDeclarationSyntax catchDeclaration when catchDeclaration.Identifier.Span.Length > 0:
                        // (catch_declaration type: (_) @argumentOrParameter.start @type @_.domain.start name: (_) ... @_.domain.end)
                        var domain = From(catchDeclaration.Type.SpanStart, catchDeclaration.Identifier.Span.End);
                        Add("argumentOrParameter", domain, domain);
                        Add("type", R(catchDeclaration.Type), domain);
                        Add("name", R(catchDeclaration.Identifier), domain);
                        break;
                }
            }

            private static bool IsStatement(SyntaxNode node)
            {
                switch (node)
                {
                    case IfStatementSyntax _:
                    case BlockSyntax _:
                        return false;
                    case StatementSyntax _:
                    case ClassDeclarationSyntax _:
                    case ConstructorDeclarationSyntax _:
                    case ConversionOperatorDeclarationSyntax _:
                    case DelegateDeclarationSyntax _:
                    case DestructorDeclarationSyntax _:
                    case EnumDeclarationSyntax _:
                    case EventDeclarationSyntax _:
                    case EventFieldDeclarationSyntax _:
                    case FieldDeclarationSyntax _:
                    case IndexerDeclarationSyntax _:
                    case InterfaceDeclarationSyntax _:
                    case MethodDeclarationSyntax _:
                    case NamespaceDeclarationSyntax _:
                    case OperatorDeclarationSyntax _:
                    case PropertyDeclarationSyntax _:
                    case RecordDeclarationSyntax _:
                    case StructDeclarationSyntax _:
                    case UsingDirectiveSyntax _:
                        return true;
                    default:
                        return false;
                }
            }

            /// <summary>(_ . "{" @interior.start.endOf "}" @interior.end.startOf .): the inside of any braces-only node.</summary>
            private void Interior(SyntaxNode node)
            {
                SyntaxToken open, close;
                switch (node)
                {
                    case BlockSyntax block: open = block.OpenBraceToken; close = block.CloseBraceToken; break;
                    case BaseTypeDeclarationSyntax type when type.OpenBraceToken.Span.Length > 0: open = type.OpenBraceToken; close = type.CloseBraceToken; break;
                    case NamespaceDeclarationSyntax ns: open = ns.OpenBraceToken; close = ns.CloseBraceToken; break;
                    case AccessorListSyntax accessors: open = accessors.OpenBraceToken; close = accessors.CloseBraceToken; break;
                    case InitializerExpressionSyntax initializer: open = initializer.OpenBraceToken; close = initializer.CloseBraceToken; break;
                    case SwitchStatementSyntax switchStatement: open = switchStatement.OpenBraceToken; close = switchStatement.CloseBraceToken; break;
                    case PropertyPatternClauseSyntax pattern: open = pattern.OpenBraceToken; close = pattern.CloseBraceToken; break;
                    default: return;
                }
                if (open.IsMissing || close.IsMissing) return;
                Add("interior", Between(open, close));
            }

            private void If(IfStatementSyntax ifStatement)
            {
                var isElseIf = ifStatement.Parent is ElseClauseSyntax;
                if (!isElseIf)
                {
                    // ((if_statement) @ifStatement @statement @branch.iteration (#not-parent-type? @ifStatement if_statement))
                    Add("ifStatement", R(ifStatement));
                    Add("statement", R(ifStatement));
                    Iterate(new[] { "branch" }, R(ifStatement));
                    // The first branch: removal runs to the "else", so the next branch moves up.
                    var end = ifStatement.Statement.Span.End;
                    // With "else if", up to the inner "if", so the "else" stays and that branch becomes the first.
                    var removalEnd = ifStatement.Else == null ? end
                        : ifStatement.Else.Statement is IfStatementSyntax inner ? inner.SpanStart : ifStatement.Else.ElseKeyword.SpanStart;
                    Add("branch", From(ifStatement.SpanStart, end), removal: From(ifStatement.SpanStart, removalEnd));
                    Add("condition", R(ifStatement.Condition), R(ifStatement));
                }
                if (ifStatement.Else == null) return;
                var elseKeyword = ifStatement.Else.ElseKeyword;
                if (ifStatement.Else.Statement is IfStatementSyntax elseIf)
                {
                    // (if_statement "else" @branch.start.startOf (if_statement condition: (_) @condition consequence: (_) @branch.end.endOf))
                    var range = From(elseKeyword.SpanStart, elseIf.Statement.Span.End);
                    Add("branch", range);
                    Add("condition", R(elseIf.Condition), range);
                }
                else if (ifStatement.Else.Statement is BlockSyntax block)
                {
                    // (if_statement "else" @branch.start alternative: (block) @branch.end)
                    Add("branch", From(elseKeyword.SpanStart, block.Span.End));
                }
            }

            private void SwitchSection(SwitchSectionSyntax section)
            {
                Add("branch", R(section));
                // (switch_section (case_switch_label . (_) @condition)) @condition.domain
                foreach (var label in section.Labels)
                {
                    if (label is CaseSwitchLabelSyntax caseLabel) { Add("condition", R(caseLabel.Value), R(section)); break; }
                    if (label is CasePatternSwitchLabelSyntax patternLabel) { Add("condition", R(patternLabel.Pattern), R(section)); break; }
                }
                // (switch_section [(case_switch_label) (default_switch_label)] @interior.start.endOf . (_) @_dummy (#not-type? @_dummy block)) @interior.end.endOf
                var first = section.Statements.FirstOrDefault();
                if (first != null && !(first is BlockSyntax) && section.Labels.Count > 0)
                    Add("interior", From(section.Labels.Last().Span.End, section.Span.End));
            }

            private void NamedFunction(SyntaxNode node, SyntaxToken identifier)
            {
                // [(delegate_declaration name: (_) @name) (local_function_statement ...) (method_declaration ...) (constructor_declaration ...)] @namedFunction @name.domain
                Add("namedFunction", R(node));
                Add("name", R(identifier), R(node));
            }

            /// <summary>(_ name: (_) @name) @name.domain</summary>
            private void Name(SyntaxToken identifier, SyntaxNode domain)
            {
                if (identifier.Span.Length > 0) Add("name", R(identifier), R(domain));
            }

            private void Name(SyntaxNode name, SyntaxNode domain) => Add("name", R(name), R(domain));

            /// <summary>(_ type: (_) @type) @type.domain</summary>
            private void Type(TypeSyntax? type, SyntaxNode domain)
            {
                if (type != null && type.Span.Length > 0) Add("type", R(type), R(domain));
            }

            private void Parameter(ParameterSyntax parameter)
            {
                Name(parameter.Identifier, parameter);
                Type(parameter.Type, parameter);
                if (parameter.Default != null)
                {
                    // (parameter name: (_) @value.leading.endOf (equals_value_clause (_) @value)) @value.domain
                    Add("value", R(parameter.Default.Value), R(parameter), leading: From(parameter.Identifier.Span.End, parameter.Default.Value.SpanStart));
                }
            }

            private void VariableDeclaration(VariableDeclarationSyntax declaration)
            {
                var parent = declaration.Parent;
                if (parent == null || parent is UsingStatementSyntax) return;
                var domain = R(parent);
                // ((_ (variable_declaration type: (_) @type (variable_declarator (identifier) @name ... (equals_value_clause (_) @value)?))) @_.domain)
                Add("type", R(declaration.Type), domain);
                foreach (var declarator in declaration.Variables)
                {
                    var identifierEnd = declarator.Identifier.Span.End;
                    var value = declarator.Initializer?.Value;
                    Add("name", R(declarator.Identifier), domain, removal: From(parent.SpanStart, value?.SpanStart ?? identifierEnd));
                    if (value != null) Add("value", R(value), domain, leading: From(identifierEnd, value.SpanStart));
                }

                // (variable_declaration type: (_) (variable_declarator)? @collectionItem.leading.endOf . (variable_declarator) @collectionItem ...)
                var delimiter = IsSingleLine(declaration) ? ", " : ",\n";
                var variables = declaration.Variables;
                for (var index = 0; index < variables.Count; index++)
                {
                    Add("collectionItem", R(variables[index]),
                        leading: index > 0 ? From(variables[index - 1].Span.End, variables[index].SpanStart) : (Range?)null,
                        trailing: index + 1 < variables.Count ? From(variables[index].Span.End, variables[index + 1].SpanStart) : (Range?)null,
                        insertionDelimiter: delimiter);
                }
                // (_ (variable_declaration type: (_) . (_) @collectionItem.iteration.start.startOf) @collectionItem.iteration.end.endOf) @collectionItem.iteration.domain
                if (variables.Count > 0)
                    Iterations.Add(new IterationCapture("collectionItem", From(variables[0].SpanStart, declaration.Span.End), R(parent)));
            }

            private void Assignment(AssignmentExpressionSyntax assignment)
            {
                // (_ (assignment_expression left: (_) @name @value.leading.endOf right: (_) @value @name.trailing.startOf) @_.domain.start . ";"? @_.domain.end)
                var domain = assignment.Parent is ExpressionStatementSyntax statement ? R(statement) : R(assignment);
                var gap = From(assignment.Left.Span.End, assignment.Right.SpanStart);
                Add("name", R(assignment.Left), domain, trailing: gap);
                Add("value", R(assignment.Right), domain, leading: gap);
                if (assignment.Parent is InitializerExpressionSyntax)
                {
                    // (initializer_expression (assignment_expression left: (_) @collectionKey right: (_) @collectionKey.trailing.startOf) @collectionKey.domain)
                    Add("collectionKey", R(assignment.Left), R(assignment), trailing: gap);
                }
            }

            private void TypeArguments(TypeArgumentListSyntax list)
            {
                // (type_argument_list (_)? @type.leading.endOf . (_) @type . (_)? @type.trailing.startOf (#insertion-delimiter! @type ", "))
                var arguments = list.Arguments;
                for (var index = 0; index < arguments.Count; index++)
                {
                    Add("type", R(arguments[index]),
                        leading: index > 0 ? From(arguments[index - 1].Span.End, arguments[index].SpanStart) : (Range?)null,
                        trailing: index + 1 < arguments.Count ? From(arguments[index].Span.End, arguments[index + 1].SpanStart) : (Range?)null,
                        insertionDelimiter: ", ");
                }
                Iterations.Add(new IterationCapture("type", Between(list.LessThanToken, list.GreaterThanToken)));
            }

            /// <summary>Arguments or parameters, each with the separators around it.</summary>
            private void Items<T>(SeparatedSyntaxList<T> items, SyntaxNode list) where T : SyntaxNode
            {
                var delimiter = IsSingleLine(list) ? ", " : ",\n";
                for (var index = 0; index < items.Count; index++)
                {
                    Add("argumentOrParameter", R(items[index]),
                        leading: index > 0 ? From(items[index - 1].Span.End, items[index].SpanStart) : (Range?)null,
                        trailing: index + 1 < items.Count ? From(items[index].Span.End, items[index + 1].SpanStart) : (Range?)null,
                        insertionDelimiter: delimiter);
                }
            }

            private void ArgumentList(SyntaxToken open, SyntaxToken close, bool empty, SyntaxNode list)
            {
                if (list.Parent == null || open.IsMissing || close.IsMissing) return;
                // (_ (argument_list "(" @argumentList.removal.start.endOf ... ")" ...) @argumentList (#child-range! @argumentList 1 -2)) @argumentList.domain
                var inside = Between(open, close);
                var content = empty ? inside : new Range(document.PositionAt(open.GetNextToken().SpanStart), document.PositionAt(close.GetPreviousToken().Span.End));
                var delimiter = empty ? "" : IsSingleLine(list) ? ", " : ",\n";
                Add("argumentList", content, R(list.Parent), removal: inside, insertionDelimiter: delimiter);
                Iterations.Add(new IterationCapture("argumentOrParameter", inside, R(list.Parent)));
                if (list is ArgumentListSyntax) Iterate(new[] { "name", "value" }, inside);
            }

            private void UsingAlias(UsingDirectiveSyntax usingDirective)
            {
                // (using_directive (name_equals (_) @name @value.leading.endOf) (_) @value @name.removal.end.startOf) @type @_.domain @name.removal.start.startOf
                var alias = usingDirective.Alias!.Name;
                var target = (SyntaxNode?)usingDirective.NamespaceOrType ?? usingDirective;
                var domain = R(usingDirective);
                Add("name", R(alias), domain, removal: From(usingDirective.SpanStart, target.SpanStart));
                Add("value", R(target), domain, leading: From(alias.Span.End, target.SpanStart));
                Add("type", R(usingDirective), domain);
            }

            private void UsingStatement(UsingStatementSyntax usingStatement)
            {
                // (using_statement (variable_declaration type: (_) @type (variable_declarator (identifier) @name @value.leading.endOf (equals_value_clause (_) @value)))) @_.domain
                var declaration = usingStatement.Declaration!;
                var domain = R(usingStatement);
                foreach (var declarator in declaration.Variables)
                {
                    var value = declarator.Initializer?.Value;
                    if (value == null) continue;
                    Add("type", R(declaration.Type), domain);
                    Add("name", R(declarator.Identifier), domain);
                    Add("value", R(value), domain, leading: From(declarator.Identifier.Span.End, value.SpanStart));
                }
            }

            private void VisitTokens(SyntaxNode root)
            {
                foreach (var token in root.DescendantTokens(descendIntoTrivia: false))
                {
                    if (token.IsKind(SyntaxKind.StringLiteralToken) && token.Parent is LiteralExpressionSyntax)
                    {
                        var text = token.Text;
                        var closing = text.LastIndexOf('"');
                        if (text.StartsWith("@\"") && closing >= 2)
                        {
                            // (verbatim_string_literal) @string @textFragment (#character-range! @textFragment 2 -1)
                            Add("string", R(token));
                            Add("textFragment", From(token.SpanStart + 2, token.SpanStart + closing));
                        }
                        else if (text.StartsWith("\"") && !text.StartsWith("\"\"\"") && closing >= 1)
                        {
                            // (string_literal) @string @textFragment (#child-range! @textFragment 0 -1 true true)
                            Add("string", R(token));
                            Add("textFragment", From(token.SpanStart + 1, token.SpanStart + closing));
                        }
                    }
                    if (IsDisqualifiedDelimiter(token)) Add("disqualifyDelimiter", R(token));
                }
            }

            private void VisitComments(SyntaxNode root)
            {
                foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: false))
                {
                    if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
                        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                        Comment(R(trivia.Span));
                    else if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
                    {
                        // Tree-sitter sees each "///" line as its own comment.
                        var start = document.PositionAt(trivia.FullSpan.Start);
                        var end = document.PositionAt(trivia.FullSpan.End);
                        for (var line = start.Line; line <= end.Line; line++)
                        {
                            var text = document.LineText(line);
                            var from = line == start.Line ? start : new Position(line, text.Length - text.TrimStart().Length);
                            var to = line == end.Line ? Position.Min(end, document.LineRange(line).End) : document.LineRange(line).End;
                            if (from < to) Comment(new Range(from, to));
                        }
                    }
                }
            }

            private void Comment(Range range)
            {
                // (comment) @comment @textFragment
                Add("comment", range);
                Add("textFragment", range);
            }

            private static bool IsDisqualifiedDelimiter(SyntaxToken token)
            {
                switch (token.Parent)
                {
                    case BinaryExpressionSyntax binary when binary.OperatorToken == token:
                    case RelationalPatternSyntax pattern when pattern.OperatorToken == token:
                    case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.PointerMemberAccessExpression) && access.OperatorToken == token:
                        return token.IsKind(SyntaxKind.MinusGreaterThanToken) || token.IsKind(SyntaxKind.LessThanToken)
                            || token.IsKind(SyntaxKind.LessThanLessThanToken) || token.IsKind(SyntaxKind.LessThanEqualsToken)
                            || token.IsKind(SyntaxKind.GreaterThanToken) || token.IsKind(SyntaxKind.GreaterThanEqualsToken)
                            || token.IsKind(SyntaxKind.GreaterThanGreaterThanToken);
                    case AssignmentExpressionSyntax assignment when assignment.OperatorToken == token:
                        return token.IsKind(SyntaxKind.LessThanLessThanEqualsToken) || token.IsKind(SyntaxKind.GreaterThanGreaterThanEqualsToken);
                    case LambdaExpressionSyntax lambda when lambda.ArrowToken == token:
                        return true;
                    default:
                        return false;
                }
            }
        }
    }
}
