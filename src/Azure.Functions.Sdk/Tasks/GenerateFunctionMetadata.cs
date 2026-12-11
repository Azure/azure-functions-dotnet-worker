// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System.IO.Abstractions;
using Azure.Functions.Sdk.Metadata;
using Microsoft.Build.Framework;

namespace Azure.Functions.Sdk.Tasks;

/// <summary>
/// Generates the 'functions.metadata' file by inspecting the compiled function app assembly and its references.
/// </summary>
/// <remarks>
/// This is used for languages which do not support the function metadata source generator, such as F#.
/// </remarks>
/// <param name="fileSystem">The file system to write the file to.</param>
[MSBuildMultiThreadableTask]
public class GenerateFunctionMetadata(IFileSystem fileSystem)
    : Microsoft.Build.Utilities.Task
{
    private const int MaxWriteAttempts = 10;
    private const int WriteRetryDelayMs = 1000;

    private readonly IFileSystem _fileSystem = Throw.IfNull(fileSystem);

    /// <summary>
    /// Initializes a new instance of the <see cref="GenerateFunctionMetadata"/> class.
    /// </summary>
    public GenerateFunctionMetadata()
        : this(new FileSystem())
    {
    }

    /// <summary>
    /// Gets or sets the path to the compiled function app assembly.
    /// </summary>
    [Required]
    public string AssemblyPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the resolved references of the function app assembly.
    /// </summary>
    public ITaskItem[] ReferencePaths { get; set; } = [];

    /// <summary>
    /// Gets or sets the path to write the 'functions.metadata' file to.
    /// </summary>
    /// <remarks>
    /// It is the callers responsibility to ensure the directory exists.
    /// </remarks>
    [Required]
    public string OutputPath { get; set; } = string.Empty;

    /// <inheritdoc />
    public override bool Execute()
    {
        string json;
        try
        {
            FunctionMetadataGenerator generator = new(Log);
            IReadOnlyList<SdkFunctionMetadata> functions = generator.Generate(AssemblyPath, ReferencePaths);
            json = FunctionMetadataJsonWriter.Serialize(functions);
        }
        catch (FunctionsMetadataGenerationException ex)
        {
            Log.LogMessage(LogMessage.Error_FunctionMetadataGenerationFailed, AssemblyPath, ex.Message);
            return false;
        }

        return TryWriteFile(json);
    }

    private bool TryWriteFile(string json)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                // Skip write if content is unchanged to preserve timestamps for incremental builds.
                if (_fileSystem.File.Exists(OutputPath)
                    && string.Equals(_fileSystem.File.ReadAllText(OutputPath), json, StringComparison.Ordinal))
                {
                    return true;
                }

                _fileSystem.File.WriteAllText(OutputPath, json);
                return true;
            }
            catch (IOException ex) when (attempt < MaxWriteAttempts)
            {
                Log.LogWarning(
                    Strings.FunctionMetadata_WriteRetry,
                    ex.Message,
                    attempt,
                    MaxWriteAttempts - 1,
                    WriteRetryDelayMs);
                Thread.Sleep(WriteRetryDelayMs);
            }
            catch (IOException ex)
            {
                Log.LogErrorFromException(ex);
                return false;
            }
        }
    }
}
