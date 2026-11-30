using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Foundatio.Repositories.Models;
using Foundatio.Repositories.Options;
using Foundatio.Repositories.Elasticsearch.Tests.Repositories.Models;
using Foundatio.Repositories.Elasticsearch.Tests.Repositories.Configuration;
using Xunit;

namespace Foundatio.Repositories.Elasticsearch.Tests;

public sealed class CacheRaceTests : ElasticRepositoryTestBase
{
    public CacheRaceTests(ITestOutputHelper output) : base(output)
    {
    }

    [Fact]
    public async Task GetByIdAsync_DoesNotRepopulateStaleDocumentAfterPatchInvalidatesCache()
    {
        var writer = new EmployeeRepository(_configuration);
        var reader = new PausingEmployeeRepository(_configuration);

        try
        {
            var employee = await writer.AddAsync(EmployeeGenerator.Default, o => o.ImmediateConsistency());

            // Start a cache-enabled read. The repository pauses after Elasticsearch
            // returns the old document but before it is written to the cache.
            Task<Employee?> readTask = reader.GetByIdAsync(employee.Id, o => o.Cache());
            await reader.CacheFillStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Persist the new value and invalidate the ID cache while the old read
            // is paused before publishing its result.
            await writer.PatchAsync(employee.Id, new PartialPatch(new { name = "Updated" }), o => o.ImmediateConsistency());

            // Let the old read continue and attempt to publish its stale result.
            reader.AllowCacheFill.TrySetResult(true);
            var readResult = await readTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.NotNull(readResult);
            Assert.Equal(employee.Name, readResult.Name);

            // A subsequent cache-enabled read must not observe the stale value.
            var cachedResult = await writer.GetByIdAsync(employee.Id, o => o.Cache());
            Assert.NotNull(cachedResult);
            Assert.Equal("Updated", cachedResult.Name);
        }
        finally
        {
            reader.AllowCacheFill.TrySetResult(true);
            reader.Dispose();
            writer.Dispose();
        }
    }

    private sealed class PausingEmployeeRepository : EmployeeRepository
    {
        public PausingEmployeeRepository(MyAppElasticConfiguration configuration) : base(configuration)
        {
        }

        public TaskCompletionSource<bool> CacheFillStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> AllowCacheFill { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task AddDocumentsToCacheAsync(ICollection<FindHit<Employee>> findHits, ICommandOptions options, bool isDirtyRead)
        {
            CacheFillStarted.TrySetResult(true);
            await AllowCacheFill.Task;
            await base.AddDocumentsToCacheAsync(findHits, options, isDirtyRead);
        }
    }
}
