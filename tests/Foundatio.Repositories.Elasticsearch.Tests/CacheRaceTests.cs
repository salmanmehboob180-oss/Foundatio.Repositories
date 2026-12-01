using System;
using System.Collections.Generic;
using System.Threading;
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
        Task<bool>? patchTask = null;

        try
        {
            var employee = await writer.AddAsync(EmployeeGenerator.Default, o => o.ImmediateConsistency());
            // AddAsync may populate the cache; force the reader down the cache-miss path.
            await _cache.RemoveAllAsync();

            Task<Employee?> readTask = reader.GetByIdAsync(employee.Id, o => o.Cache());
            await reader.CacheFillStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            // The writer persists B, then waits for the reader's cache-fill lock before invalidating A.
            patchTask = writer.PatchAsync(employee.Id, new PartialPatch(new { name = "Updated" }), o => o.ImmediateConsistency());

            Employee? persistedDocument = null;
            using (var pollCancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                pollCancellation.CancelAfter(TimeSpan.FromSeconds(10));
                while (!pollCancellation.IsCancellationRequested)
                {
                    persistedDocument = await writer.GetByIdAsync(employee.Id, o => o.Cache(false));
                    if (persistedDocument?.Name == "Updated")
                        break;

                    await Task.Delay(TimeSpan.FromMilliseconds(25), pollCancellation.Token);
                }
            }

            Assert.NotNull(persistedDocument);
            Assert.Equal("Updated", persistedDocument.Name);
            Assert.False(patchTask.IsCompleted);

            // Let the older reader publish A. The waiting writer must then invalidate it before completing.
            reader.AllowCacheFill.TrySetResult(true);
            var readResult = await readTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.NotNull(readResult);
            Assert.Equal(employee.Name, readResult.Name);

            Assert.True(await patchTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            var cachedResult = await writer.GetByIdAsync(employee.Id, o => o.Cache());
            Assert.NotNull(cachedResult);
            Assert.Equal("Updated", cachedResult.Name);
        }
        finally
        {
            reader.AllowCacheFill.TrySetResult(true);
            if (patchTask is not null)
            {
                try
                {
                    await patchTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                }
                catch
                {
                    // Preserve the original test failure while ensuring the writer is no longer blocked.
                }
            }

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
