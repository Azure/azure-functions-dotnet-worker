// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using Microsoft.Azure.WebJobs.Hosting;

[assembly: TestExtension.LocalStartup(typeof(TestExtension.LocalGenericStartup))]
[assembly: TestExtension.CrossAssemblyStartup(typeof(TestExtension.ExternalGenericStartup))]

namespace TestExtension
{
    public class LocalStartupBaseAttribute<T> : WebJobsStartupAttribute
    {
        public LocalStartupBaseAttribute(Type startupType)
            : base(startupType)
        {
        }
    }

    public class LocalStartupAttribute : LocalStartupBaseAttribute<Settings>
    {
        public LocalStartupAttribute(Type startupType)
            : base(startupType)
        {
        }
    }

    public class CrossAssemblyStartupAttribute : GenericStartupBaseAttribute<Settings>
    {
        public CrossAssemblyStartupAttribute(Type startupType)
            : base(startupType)
        {
        }
    }

    public class Settings
    {
    }

    public class LocalGenericStartup
    {
    }

    public class ExternalGenericStartup
    {
    }
}
