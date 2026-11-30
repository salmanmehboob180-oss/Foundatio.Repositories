using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Foundatio.Repositories.Models;
using Foundatio.Repositories.Options;
using Foundatio.Xunit;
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
            // AddAsync may populate the cache; force the reader down the cache-miss path.
            await _cache.RemoveAllAsync();

            Task<Employee?> readTask = reader.GetByIdAsync(employee.Id, o => o.Cache());
            await reader.CacheFillStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            await writer.PatchAsync(employee.Id, new PartialPatch(new { name = "Updated" }), o => o.ImmediateConsistency());

            // Verify the successful write invalidated the old entry and a fresh cached read sees B.
            var updatedBeforeRelease = await writer.GetByIdAsync(employee.Id, o => o.Cache());
            Assert.NotNull(updatedBeforeRelease);
            Assert.Equal("Updated", updatedBeforeRelease.Name);

            reader.AllowCacheFill.TrySetResult(true);
            var readResult = await readTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.NotNull(readResult);
            Assert.Equal(employee.Name, readResult.Name);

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
