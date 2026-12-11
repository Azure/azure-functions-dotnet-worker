// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.Azure.Functions.Worker.Sdk.Analyzers
{
    /// <summary>
    /// Reports functions that bind to <c>ServiceBusSessionMessageActions</c> while their
    /// <c>ServiceBusTrigger</c> does not enable sessions. Such a binding always fails at runtime.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public class ServiceBusSessionMessageActionsAnalyzer : DiagnosticAnalyzer
    {
        private const string IsSessionsEnabledPropertyName = "IsSessionsEnabled";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(DiagnosticDescriptors.SessionMessageActionsRequiresSessions);

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

            context.RegisterCompilationStartAction(compilationContext =>
            {
                var sessionActionsType = compilationContext.Compilation.GetTypeByMetadataName(Constants.Types.ServiceBusSessionMessageActions);
                var triggerAttributeType = compilationContext.Compilation.GetTypeByMetadataName(Constants.Types.ServiceBusTriggerAttribute);
                if (sessionActionsType is null || triggerAttributeType is null)
                {
                    return;
                }

                compilationContext.RegisterSymbolAction(c => AnalyzeMethod(c, sessionActionsType, triggerAttributeType), SymbolKind.Method);
            });
        }

        private static void AnalyzeMethod(SymbolAnalysisContext context, INamedTypeSymbol sessionActionsType, INamedTypeSymbol triggerAttributeType)
        {
            var method = (IMethodSymbol)context.Symbol;
            if (!method.IsFunction(context))
            {
                return;
            }

            var triggerAttribute = method.Parameters
                .SelectMany(p => p.GetAttributes())
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, triggerAttributeType));

            if (triggerAttribute is null || IsSessionsEnabled(triggerAttribute))
            {
                return;
            }

            foreach (var parameter in method.Parameters)
            {
                if (SymbolEqualityComparer.Default.Equals(parameter.Type, sessionActionsType))
                {
                    var location = parameter.Locations.FirstOrDefault() ?? Location.None;
                    context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.SessionMessageActionsRequiresSessions, location, parameter.Name));
                }
            }
        }

        private static bool IsSessionsEnabled(AttributeData triggerAttribute)
        {
            foreach (var namedArgument in triggerAttribute.NamedArguments)
            {
                if (namedArgument.Key == IsSessionsEnabledPropertyName && namedArgument.Value.Value is bool enabled)
                {
                    return enabled;
                }
            }

            return false;
        }
    }
}
