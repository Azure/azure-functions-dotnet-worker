// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// Exception thrown when function metadata cannot be generated due to an invalid function definition.
/// </summary>
internal sealed class FunctionsMetadataGenerationException(string message) : Exception(message);
