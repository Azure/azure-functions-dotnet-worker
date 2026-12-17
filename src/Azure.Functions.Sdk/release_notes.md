## What's Changed

<!-- Please add your release notes in the following format:
- My change description (#PR/#issue)
-->

- Add F# support: generate `functions.metadata` from the compiled assembly for projects that cannot use the metadata source generator. Enabled automatically for F# and opt-in for other languages via `FunctionsGenerateMetadataFile`. (#3508)

### Azure.Functions.Sdk 1.1.1

- Fix Visual Studio zip deployments failing when the deployment endpoint returns an empty response. (#3539)
- Prevented SDK build and publish tasks from leaving scanned assemblies, dependencies, or deployment zip files locked after use. (#3540, #3536)
- Generated extension projects now declare the SDK package version, allowing direct builds to resolve the SDK and report AZFW0109 without requiring a `global.json` pin. (#3541)
