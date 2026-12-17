// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using Microsoft.Azure.WebJobs.Hosting;

namespace TestExtension
{
    public class ExternalStartupAttribute : WebJobsStartupAttribute
    {
        public ExternalStartupAttribute(Type startupType)
            : base(startupType)
        {
        }
    }
}
