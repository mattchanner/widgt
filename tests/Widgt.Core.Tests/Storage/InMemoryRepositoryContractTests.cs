// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Storage;
using Widgt.Tests;

namespace Widgt.Core.Tests.Storage;

public sealed class InMemoryRepositoryContractTests : WidgetRepositoryContract
{
    protected override Task<IWidgetRepository> CreateAsync() =>
        Task.FromResult<IWidgetRepository>(new InMemoryWidgetRepository());
}
