// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

[assembly: TestExtension.ExternalStartup(typeof(TestExtension.ForwardedStartup))]
[assembly: TestExtension.StartupAttributeContainer.NestedStartup(typeof(TestExtension.NestedForwardedStartup))]

namespace TestExtension
{
    public class ForwardedStartup
    {
    }

    public class NestedForwardedStartup
    {
    }
}
