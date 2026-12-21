// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using Microsoft.Azure.WebJobs.Hosting;

[assembly: TestExtension.OneArgumentStartup(typeof(TestExtension.GenericWebJobsStartup<string>))]
[assembly: WebJobsStartup(typeof(TestExtension.GenericWebJobsStartup<string>))]
[assembly: WebJobsStartup(typeof(TestExtension.GenericWebJobsStartup<string>), "Explicit")]
[assembly: TestExtension.OneArgumentStartup(typeof(TestExtension.Container<int>.NestedStartup<string>))]
[assembly: WebJobsStartup(typeof(TestExtension.Container<int>.NestedStartup<string>))]
[assembly: WebJobsStartup(typeof(TestExtension.GenericWebJobsStartup<Dictionary<string, int[,]>>), "Complex")]
[assembly: TestExtension.OneArgumentStartup(typeof(Dictionary<string, int>))]

namespace TestExtension
{
    public class OneArgumentStartupAttribute : WebJobsStartupAttribute
    {
        public OneArgumentStartupAttribute(Type startupType)
            : base(startupType)
        {
        }
    }

    public class GenericWebJobsStartup<T>
    {
    }

    public class Container<T>
    {
        public class NestedStartup<TValue>
        {
        }
    }
}
