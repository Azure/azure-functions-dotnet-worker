// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

namespace Azure.Functions.Sdk.Metadata;

/// <summary>
/// The metadata of a single function, as written to the 'functions.metadata' file.
/// </summary>
internal sealed class SdkFunctionMetadata
{
    public string? Name { get; set; }

    public string? ScriptFile { get; set; }

    public string? FunctionDirectory { get; set; }

    public string? EntryPoint { get; set; }

    public string? Language { get; set; }

    public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>();

    /// <summary>
    /// Gets the bindings of this function. Each binding is an insertion-ordered set of key/value pairs.
    /// </summary>
    public IList<IDictionary<string, object>> Bindings { get; } = [];

    public SdkRetryOptions? Retry { get; set; }
}

/// <summary>
/// The retry options of a function.
/// </summary>
internal sealed class SdkRetryOptions
{
    public string? Strategy { get; set; }

    public int MaxRetryCount { get; set; }

    public string? DelayInterval { get; set; }

    public string? MinimumInterval { get; set; }

    public string? MaximumInterval { get; set; }
}
