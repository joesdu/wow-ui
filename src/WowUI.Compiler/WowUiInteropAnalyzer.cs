using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace WowUI.Compiler;

/// <summary>
/// Roslyn semantic diagnostic analyzer validating C# and <c>.wowui</c> component interop contracts
/// across both user-authored C# files and generated <c>.wowui.g.cs</c> files (via mapped <c>#line</c> spans).
/// Specifically detects assigning async lambdas, <c>Func&lt;Task&gt;</c>/<c>Func&lt;ValueTask&gt;</c> delegates,
/// or Task-returning method groups to synchronous <c>void</c>-returning <c>WowComponent</c> event properties
/// so silent <c>async void</c> or unobserved task drops are reported as <c>WOW029</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WowUiInteropAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic ID reported when an async handler is assigned to a synchronous component delegate property.</summary>
    public const string AsyncDelegateOnSyncEventDiagnosticId = "WOW029";

#pragma warning disable RS2008 // Analyzer release tracking is intentionally not enabled in this internal compiler package.
    private static readonly DiagnosticDescriptor AsyncDelegateOnSyncEventRule = new DiagnosticDescriptor(
        id: AsyncDelegateOnSyncEventDiagnosticId,
        title: "Async delegate assigned to synchronous component event",
        messageFormat: "Cannot assign an async delegate or Task-returning handler to synchronous component delegate '{0}.{1}'. Wrap the call with 'UiAsyncRuntime.RunFireAndForget(...)' or declare the property as 'Func<Task>'.",
        category: "WowUI.Compiler",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Assigning an async lambda, Func<Task>/Func<ValueTask>, or Task-returning method to a synchronous void-returning WowComponent event property either degrades into 'async void' or silently drops the returned task.");
#pragma warning restore RS2008

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(AsyncDelegateOnSyncEventRule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            return;
        }

        // Analyze and report on generated .wowui.g.cs files so diagnostics map back to .wowui via #line directives.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationContext =>
        {
            var compilation = compilationContext.Compilation;
            var wowComponentType = compilation.GetTypeByMetadataName("WowUI.Core.WowComponent");
            if (wowComponentType is null)
            {
                return;
            }

            var taskTypes = new KnownTaskTypes(
                compilation.GetTypeByMetadataName("System.Threading.Tasks.Task"),
                compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1"),
                compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask"),
                compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1"));

            compilationContext.RegisterSyntaxNodeAction(
                syntaxContext => AnalyzeSimpleAssignment(syntaxContext, wowComponentType, taskTypes),
                SyntaxKind.SimpleAssignmentExpression);
        });
    }

    private static void AnalyzeSimpleAssignment(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol wowComponentType,
        KnownTaskTypes taskTypes)
    {
        if (context.Node is not AssignmentExpressionSyntax assignment)
        {
            return;
        }

        var semanticModel = context.SemanticModel;
        var ct = context.CancellationToken;
        if (semanticModel.GetSymbolInfo(assignment.Left, ct).Symbol is not IPropertySymbol property)
        {
            return;
        }

        if (property.IsStatic || property.ContainingType is null)
        {
            return;
        }

        if (!DerivesFrom(property.ContainingType, wowComponentType))
        {
            return;
        }

        if (property.Type is not INamedTypeSymbol targetDelegateType ||
            targetDelegateType.TypeKind != TypeKind.Delegate ||
            targetDelegateType.DelegateInvokeMethod is null ||
            !targetDelegateType.DelegateInvokeMethod.ReturnsVoid)
        {
            return;
        }

        var valueOp = semanticModel.GetOperation(assignment.Right, ct);
        if (!IsAsyncOrTaskDiscardingValue(assignment.Right, valueOp, semanticModel, taskTypes, ct))
        {
            return;
        }

        var location = assignment.Right.GetLocation();
        context.ReportDiagnostic(Diagnostic.Create(
            AsyncDelegateOnSyncEventRule,
            location,
            property.ContainingType.Name,
            property.Name));
    }

    private static bool IsAsyncOrTaskDiscardingValue(
        ExpressionSyntax rightSyntax,
        IOperation? valueOperation,
        SemanticModel semanticModel,
        KnownTaskTypes taskTypes,
        System.Threading.CancellationToken cancellationToken)
    {
        if (valueOperation is not null &&
            IsAsyncOrTaskDiscardingOperation(valueOperation, semanticModel, taskTypes, cancellationToken))
        {
            return true;
        }

        // Syntax + SemanticModel fallback for invalid conversions (e.g. CS0029 / CS0407 method groups or Func<Task>).
        var unwrappedSyntax = UnwrapParenthesizedSyntax(rightSyntax);
        var typeInfo = semanticModel.GetTypeInfo(unwrappedSyntax, cancellationToken);
        if (IsAsyncDelegateType(typeInfo.Type, taskTypes))
        {
            return true;
        }

        return IsTaskOnlyMethodGroupSyntax(unwrappedSyntax, semanticModel, taskTypes, cancellationToken);
    }

    private static bool IsAsyncOrTaskDiscardingOperation(
        IOperation valueOperation,
        SemanticModel semanticModel,
        KnownTaskTypes taskTypes,
        System.Threading.CancellationToken cancellationToken)
    {
        var current = UnwrapConversionsAndParentheses(valueOperation);

        // 1. Delegate creation wrapping an anonymous function, method group, or invalid conversion target (e.g. CS0407)
        if (current is IDelegateCreationOperation delegateCreation)
        {
            return IsAsyncOrTaskDiscardingOperation(delegateCreation.Target, semanticModel, taskTypes, cancellationToken);
        }

        // 2. Direct anonymous function (e.g. error/invalid conversion context)
        if (current is IAnonymousFunctionOperation directAnon)
        {
            return IsAsyncOrTaskDiscardingAnonymousFunction(directAnon, taskTypes);
        }

        // 3. Direct method reference returning Task / ValueTask
        if (current is IMethodReferenceOperation directMethodRef)
        {
            return taskTypes.IsTaskLike(directMethodRef.Method.ReturnType);
        }

        // 4. Direct delegate value whose Invoke returns Task / ValueTask (e.g. Func<Task>, Func<ValueTask>)
        if (IsAsyncDelegateType(current.Type, taskTypes))
        {
            return true;
        }

        // 5. Invalid operation (e.g. failed method-group conversion like OnClick = SaveTxtAsync)
        if (current is IInvalidOperation invalidOp)
        {
            foreach (var child in invalidOp.ChildOperations)
            {
                if (IsAsyncOrTaskDiscardingOperation(child, semanticModel, taskTypes, cancellationToken))
                {
                    return true;
                }
            }

            if (current.Syntax is ExpressionSyntax exprSyntax &&
                IsTaskOnlyMethodGroupSyntax(UnwrapParenthesizedSyntax(exprSyntax), semanticModel, taskTypes, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAsyncDelegateType(ITypeSymbol? type, KnownTaskTypes taskTypes)
    {
        return type is INamedTypeSymbol valueDelegateType &&
               valueDelegateType.TypeKind == TypeKind.Delegate &&
               valueDelegateType.DelegateInvokeMethod is not null &&
               taskTypes.IsTaskLike(valueDelegateType.DelegateInvokeMethod.ReturnType);
    }

    private static bool IsTaskOnlyMethodGroupSyntax(
        ExpressionSyntax syntax,
        SemanticModel semanticModel,
        KnownTaskTypes taskTypes,
        System.Threading.CancellationToken cancellationToken)
    {
        var symbolInfo = semanticModel.GetSymbolInfo(syntax, cancellationToken);
        if (symbolInfo.Symbol is IMethodSymbol singleMethod)
        {
            return taskTypes.IsTaskLike(singleMethod.ReturnType);
        }

        var candidates = !symbolInfo.CandidateSymbols.IsDefaultOrEmpty
            ? symbolInfo.CandidateSymbols
            : semanticModel.GetMemberGroup(syntax, cancellationToken);
        if (candidates.IsDefaultOrEmpty)
        {
            return false;
        }

        var sawTaskMethod = false;
        var sawVoidMethod = false;
        for (var i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] is IMethodSymbol candidate)
            {
                if (candidate.ReturnsVoid)
                {
                    sawVoidMethod = true;
                }
                else if (taskTypes.IsTaskLike(candidate.ReturnType))
                {
                    sawTaskMethod = true;
                }
            }
        }

        return sawTaskMethod && !sawVoidMethod;
    }

    private static ExpressionSyntax UnwrapParenthesizedSyntax(ExpressionSyntax syntax)
    {
        while (syntax is ParenthesizedExpressionSyntax paren)
        {
            syntax = paren.Expression;
        }

        return syntax;
    }

    private static bool IsAsyncOrTaskDiscardingAnonymousFunction(
        IAnonymousFunctionOperation anonFunc,
        KnownTaskTypes taskTypes)
    {
        // Prevents silent 'async void' delegate synthesis (e.g. OnClick={async () => await SaveAsync()}).
        if (anonFunc.Symbol.IsAsync)
        {
            return true;
        }

        // Prevents silently discarding a returned Task/ValueTask in an expression-bodied lambda
        // (e.g. OnClick={() => SaveTxtAsync()}). Roslyn synthesizes a trailing implicit IReturnOperation
        // after the expression statement inside the implicit body block, so inspect Operations[0].
        if (anonFunc.Syntax is LambdaExpressionSyntax { ExpressionBody: not null } &&
            anonFunc.Body.Operations.Length > 0 &&
            anonFunc.Body.Operations[0] is IExpressionStatementOperation exprStmt &&
            exprStmt.Operation is not IAssignmentOperation)
        {
            var innerExpr = UnwrapConversionsAndParentheses(exprStmt.Operation);
            return taskTypes.IsTaskLike(innerExpr.Type);
        }

        return false;
    }

    private static IOperation UnwrapConversionsAndParentheses(IOperation operation)
    {
        while (true)
        {
            if (operation is IParenthesizedOperation paren)
            {
                operation = paren.Operand;
                continue;
            }

            if (operation is IConversionOperation conv)
            {
                operation = conv.Operand;
                continue;
            }

            return operation;
        }
    }

    private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol baseType)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
            {
                return true;
            }
        }
        return false;
    }

    private readonly struct KnownTaskTypes
    {
        private readonly INamedTypeSymbol? _task;
        private readonly INamedTypeSymbol? _taskOfT;
        private readonly INamedTypeSymbol? _valueTask;
        private readonly INamedTypeSymbol? _valueTaskOfT;

        public KnownTaskTypes(
            INamedTypeSymbol? task,
            INamedTypeSymbol? taskOfT,
            INamedTypeSymbol? valueTask,
            INamedTypeSymbol? valueTaskOfT)
        {
            _task = task;
            _taskOfT = taskOfT;
            _valueTask = valueTask;
            _valueTaskOfT = valueTaskOfT;
        }

        public bool IsTaskLike(ITypeSymbol? type)
        {
            if (type is not INamedTypeSymbol named)
            {
                return false;
            }

            if (_task is not null && SymbolEqualityComparer.Default.Equals(named, _task))
            {
                return true;
            }

            if (_valueTask is not null && SymbolEqualityComparer.Default.Equals(named, _valueTask))
            {
                return true;
            }

            if (named.IsGenericType)
            {
                var orig = named.OriginalDefinition;
                if (_taskOfT is not null && SymbolEqualityComparer.Default.Equals(orig, _taskOfT))
                {
                    return true;
                }
                if (_valueTaskOfT is not null && SymbolEqualityComparer.Default.Equals(orig, _valueTaskOfT))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
