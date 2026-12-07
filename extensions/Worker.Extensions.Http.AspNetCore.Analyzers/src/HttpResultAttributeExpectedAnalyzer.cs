// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class HttpResultAttributeExpectedAnalyzer : DiagnosticAnalyzer
    {
        private const string FunctionAttributeFullName = "Microsoft.Azure.Functions.Worker.FunctionAttribute";
        private const string HttpTriggerAttributeFullName = "Microsoft.Azure.Functions.Worker.HttpTriggerAttribute";
        private const string HttpResultAttributeFullName = "Microsoft.Azure.Functions.Worker.HttpResultAttribute";
        public const string HttpResponseDataFullName = "Microsoft.Azure.Functions.Worker.Http.HttpResponseData";
        public const string OutputBindingFullName = "Microsoft.Azure.Functions.Worker.Extensions.Abstractions.OutputBindingAttribute";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(DiagnosticDescriptors.MultipleOutputHttpTriggerWithoutHttpResultAttribute,
                                                                                                DiagnosticDescriptors.MultipleOutputWithHttpResponseDataWithoutHttpResultAttribute,
                                                                                                DiagnosticDescriptors.UnsupportedHttpResultPropertyType);

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
            context.RegisterSyntaxNodeAction(AnalyzeMethod, SyntaxKind.MethodDeclaration);
        }

        private static void AnalyzeMethod(SyntaxNodeAnalysisContext context)
        {
            var semanticModel = context.SemanticModel;
            var methodDeclaration = (MethodDeclarationSyntax)context.Node;

            var functionAttributeSymbol = semanticModel.Compilation.GetTypeByMetadataName(FunctionAttributeFullName);
            var functionNameAttribute = methodDeclaration.AttributeLists
                .SelectMany(attrList => attrList.Attributes)
                .Where(attr => SymbolEqualityComparer.Default.Equals(semanticModel.GetTypeInfo(attr).Type, functionAttributeSymbol));

            if (!functionNameAttribute.Any())
            {
                return;
            }

            var functionName = functionNameAttribute.First().ArgumentList.Arguments[0]; // only one argument in FunctionAttribute which is the function name

            var httpTriggerAttributeSymbol = semanticModel.Compilation.GetTypeByMetadataName(HttpTriggerAttributeFullName);
            var hasHttpTriggerAttribute = methodDeclaration.ParameterList.Parameters
                .SelectMany(param => param.AttributeLists)
                .SelectMany(attrList => attrList.Attributes)
                .Select(attr => semanticModel.GetTypeInfo(attr).Type)
                .Any(attrSymbol => SymbolEqualityComparer.Default.Equals(attrSymbol, httpTriggerAttributeSymbol));

            if (!hasHttpTriggerAttribute)
            {
                return;
            }

            var returnType = methodDeclaration.ReturnType;
            var returnTypeSymbol = semanticModel.GetTypeInfo(returnType).Type;

            if (returnTypeSymbol is null)
            {
                return;
            }

            if (SymbolUtils.TryUnwrapTaskOfT(returnTypeSymbol, semanticModel, out var innerSymbol))
            {
                returnTypeSymbol = innerSymbol;
            }

            if (IsHttpReturnType(returnTypeSymbol, semanticModel))
            {
                return;
            }

            var outputBindingSymbol = semanticModel.Compilation.GetTypeByMetadataName(OutputBindingFullName);
            var hasOutputBindingProperty = returnTypeSymbol.GetMembers()
                .OfType<IPropertySymbol>()
                .Any(prop => prop.GetAttributes().Any(attr => attr.AttributeClass.IsOrDerivedFrom(outputBindingSymbol)));

            if (!hasOutputBindingProperty)
            {
                return;
            }

            var httpResponseDataSymbol = semanticModel.Compilation.GetTypeByMetadataName(HttpResponseDataFullName);
            var hasHttpResponseData = returnTypeSymbol.GetMembers()
                .OfType<IPropertySymbol>()
                .Any(prop => SymbolEqualityComparer.Default.Equals(prop.Type, httpResponseDataSymbol));

            var httpResultAttributeSymbol = semanticModel.Compilation.GetTypeByMetadataName(HttpResultAttributeFullName);
            var hasHttpResultAttribute = returnTypeSymbol.GetMembers()
                .SelectMany(member => member.GetAttributes())
                .Any(attr => SymbolEqualityComparer.Default.Equals(attr.AttributeClass, httpResultAttributeSymbol));

            if (!hasHttpResultAttribute && !hasHttpResponseData)
            {
                var diagnostic = Diagnostic.Create(DiagnosticDescriptors.MultipleOutputHttpTriggerWithoutHttpResultAttribute, methodDeclaration.ReturnType.GetLocation(), functionName.ToString());
                context.ReportDiagnostic(diagnostic);
            }

            if (!hasHttpResultAttribute && hasHttpResponseData)
            {
                var diagnostic = Diagnostic.Create(DiagnosticDescriptors.MultipleOutputWithHttpResponseDataWithoutHttpResultAttribute, methodDeclaration.ReturnType.GetLocation(), functionName.ToString());
                context.ReportDiagnostic(diagnostic);
            }

            // A property marked with [HttpResult] whose type the ASP.NET Core
            // integration cannot turn into an HTTP response (see
            // FunctionsHttpProxyingMiddleware.TryHandleHttpResult, which only
            // handles HttpResponseData, IActionResult and IResult) is silently
            // dropped at runtime: the call returns 200 with an empty body and
            // only a Trace-level "No HTTP response returned" message. Diagnose it.
            var httpResultProperties = returnTypeSymbol.GetMembers()
                .OfType<IPropertySymbol>()
                .Where(prop => prop.GetAttributes().Any(attr => SymbolEqualityComparer.Default.Equals(attr.AttributeClass, httpResultAttributeSymbol)));

            foreach (var httpResultProperty in httpResultProperties)
            {
                if (!IsSupportedHttpResultType(httpResultProperty.Type, semanticModel))
                {
                    var propertySyntax = httpResultProperty.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as PropertyDeclarationSyntax;
                    var location = propertySyntax?.Identifier.GetLocation() ?? methodDeclaration.ReturnType.GetLocation();
                    var diagnostic = Diagnostic.Create(DiagnosticDescriptors.UnsupportedHttpResultPropertyType, location, httpResultProperty.Name, functionName.ToString(), httpResultProperty.Type.ToDisplayString());
                    context.ReportDiagnostic(diagnostic);
                }
            }
        }

        private static bool IsSupportedHttpResultType(ITypeSymbol type, SemanticModel semanticModel)
        {
            if (type is IErrorTypeSymbol)
            {
                return true;
            }

            // A nullable struct is boxed as its underlying value when the
            // property is read, so Nullable<T> supports the response exactly
            // when T does (see FunctionsHttpProxyingMiddleware.TryHandleHttpResult,
            // which switches on the runtime value). Unwrap before checking the
            // interfaces: Nullable<T> itself implements neither IActionResult
            // nor IResult, so without this a populated nullable result struct
            // would be incorrectly rejected.
            if (type is INamedTypeSymbol nullableType
                && nullableType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            {
                type = nullableType.TypeArguments[0];
            }

            // object can hold any runtime value, including a supported
            // IActionResult/IResult (for example, new OkObjectResult(...)):
            // TryHandleHttpResult receives the actual property value, so such
            // a response works at runtime. The declared type alone cannot
            // prove the value is unsupported, so do not report it. A concrete
            // unsupported type (plain DTO, string, ...) is still diagnosed.
            if (type.SpecialType == SpecialType.System_Object)
            {
                return true;
            }

            var httpResponseDataSymbol = semanticModel.Compilation.GetTypeByMetadataName(HttpResponseDataFullName);
            if (type.IsOrDerivedFrom(httpResponseDataSymbol))
            {
                return true;
            }

            var iActionResultType = semanticModel.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Mvc.IActionResult");
            var iResultType = semanticModel.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.IResult");

            if (SymbolEqualityComparer.Default.Equals(type, iActionResultType) ||
                SymbolEqualityComparer.Default.Equals(type, iResultType))
            {
                return true;
            }

            if (type is INamedTypeSymbol namedType)
            {
                foreach (var iface in namedType.AllInterfaces)
                {
                    if (SymbolEqualityComparer.Default.Equals(iface, iActionResultType) ||
                        SymbolEqualityComparer.Default.Equals(iface, iResultType))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsHttpReturnType(ISymbol symbol, SemanticModel semanticModel)
        {
            var httpRequestDataType = semanticModel.Compilation.GetTypeByMetadataName("Microsoft.Azure.Functions.Worker.Http.HttpRequestData");

            if (SymbolEqualityComparer.Default.Equals(symbol, httpRequestDataType))
            {
                return true;
            }

            var iActionResultType = semanticModel.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Mvc.IActionResult");
            var iResultType = semanticModel.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.IResult");

            // these two types may be false if the user is not using ASP.NET Core Integration
            if (SymbolEqualityComparer.Default.Equals(symbol, iActionResultType) ||
                SymbolEqualityComparer.Default.Equals(symbol, iResultType))
            {
                return false;
            }

            return SymbolEqualityComparer.Default.Equals(symbol, iActionResultType) || SymbolEqualityComparer.Default.Equals(symbol, iResultType);
        }
    }
}
