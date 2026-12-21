// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using Microsoft.Azure.WebJobs.Hosting;

[assembly: TestExtension.CustomStartup(typeof(TestExtension.PropertyStartup), Mode = TestExtension.StartupMode.Fast)]
[assembly: TestExtension.CustomStartup(typeof(TestExtension.FieldStartup), Flags = TestExtension.StartupFlags.All)]
[assembly: TestExtension.CustomStartup(typeof(TestExtension.NamedStartup), "Explicit", Mode = TestExtension.StartupMode.Fast)]
[assembly: TestExtension.CustomStartup(typeof(TestExtension.DefaultStartup), null, Flags = TestExtension.StartupFlags.All)]

namespace TestExtension
{
    public enum StartupMode : byte
    {
        Fast = 1,
    }

    public enum StartupFlags : long
    {
        All = long.MaxValue,
    }

    public class CustomStartupAttribute : WebJobsStartupAttribute
    {
        public CustomStartupAttribute(Type startupType)
            : base(startupType)
        {
        }

        public CustomStartupAttribute(Type startupType, string name)
            : base(startupType, name)
        {
        }

        public StartupMode Mode { get; set; }

        public StartupFlags Flags;
    }

    public class PropertyStartup
    {
    }

    public class FieldStartup
    {
    }

    public class NamedStartup
    {
    }

    public class DefaultStartup
    {
    }
}
