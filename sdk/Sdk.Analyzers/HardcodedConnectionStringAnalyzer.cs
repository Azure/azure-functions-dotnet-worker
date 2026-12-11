// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.Azure.Functions.Worker.Sdk.Analyzers
{
    /// <summary>
    /// Reports binding attributes whose 'Connection' property holds a raw connection string
    /// instead of the name of an app setting or environment variable.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public class HardcodedConnectionStringAnalyzer : DiagnosticAnalyzer
    {
        private const string ConnectionPropertyName = "Connection";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(DiagnosticDescriptors.HardcodedConnectionString);

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

            context.RegisterCompilationStartAction(compilationContext =>
            {
                var bindingAttributeType = compilationContext.Compilation.GetTypeByMetadataName(Constants.Types.BindingAttribute);
                if (bindingAttributeType is null)
                {
                    return;
                }

                compilationContext.RegisterSymbolAction(c => AnalyzeMethod(c, bindingAttributeType), SymbolKind.Method);
                compilationContext.RegisterSymbolAction(c => AnalyzeAttributes(c, c.Symbol.GetAttributes(), bindingAttributeType), SymbolKind.Property);
            });
        }

        private static void AnalyzeMethod(SymbolAnalysisContext context, INamedTypeSymbol bindingAttributeType)
        {
            var method = (IMethodSymbol)context.Symbol;
            if (!method.IsFunction(context))
            {
                return;
            }

            foreach (var parameter in method.Parameters)
            {
                AnalyzeAttributes(context, parameter.GetAttributes(), bindingAttributeType);
            }

            // Output bindings for the return value are declared on the method itself.
            AnalyzeAttributes(context, method.GetAttributes(), bindingAttributeType);
            AnalyzeAttributes(context, method.GetReturnTypeAttributes(), bindingAttributeType);
        }

        private static void AnalyzeAttributes(SymbolAnalysisContext context, ImmutableArray<AttributeData> attributes, INamedTypeSymbol bindingAttributeType)
        {
            foreach (var attribute in attributes)
            {
                if (!bindingAttributeType.IsAssignableFrom(attribute.AttributeClass))
                {
                    continue;
                }

                foreach (KeyValuePair<string, TypedConstant> namedArgument in attribute.NamedArguments)
                {
                    if (namedArgument.Key != ConnectionPropertyName
                        || namedArgument.Value.Value is not string connection
                        || !IsConnectionString(connection))
                    {
                        continue;
                    }

                    context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.HardcodedConnectionString,
                        GetConnectionArgumentLocation(attribute, context.CancellationToken), attribute.AttributeClass.Name));
                }
            }
        }

        /// <summary>
        /// App setting and environment variable names cannot contain '=', while every connection string
        /// is a list of key=value pairs (for example "AccountName=...;AccountKey=...").
        /// </summary>
        internal static bool IsConnectionString(string value) => value.IndexOf('=') >= 0;

        private static Location GetConnectionArgumentLocation(AttributeData attribute, System.Threading.CancellationToken cancellationToken)
        {
            var syntaxReference = attribute.ApplicationSyntaxReference;
            if (syntaxReference is null)
            {
                return Location.None;
            }

            if (syntaxReference.GetSyntax(cancellationToken) is AttributeSyntax attributeSyntax && attributeSyntax.ArgumentList is not null)
            {
                foreach (var argument in attributeSyntax.ArgumentList.Arguments)
                {
                    if (argument.NameEquals?.Name.Identifier.ValueText == ConnectionPropertyName)
                    {
                        return argument.GetLocation();
                    }
                }
            }

            return Location.Create(syntaxReference.SyntaxTree, syntaxReference.Span);
        }
    }
}
