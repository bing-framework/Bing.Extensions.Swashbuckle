using System.Text;
using Bing.Swashbuckle.Aggregation;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class TenantPublicationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_while_waiting_for_publication_is_classified_and_does_not_publish(bool callerCancellation)
    {
        using var clock = new BlockingClock();
        var control = new SourceControl();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock); services.AddSingleton(control);
        services.AddScoped<ISwaggerTenantDocumentSource, PublicationSource>();
        services.AddSwaggerTenantDocuments(options =>
        {
            options.DocumentNames.Add("v1");
            options.BuildTimeout = TimeSpan.FromSeconds(callerCancellation ? 20 : 2);
        });
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        static SwaggerTenantContext Tenant(string name) => new(name, "reader", "1", "1");
        await store.GetDocumentAsync(Tenant("warm"), "v1");
        using var caller = new CancellationTokenSource();
        var pending = store.GetDocumentAsync(Tenant("cold"), "v1", caller.Token);
        await control.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 暖读取的真实 TTL 检查持有存储锁，冷构建随后完成释放并等待同一发布锁。
        clock.BlockNextTimestamp = true;
        var warm = Task.Run(() => store.GetDocumentAsync(Tenant("warm"), "v1"));
        try
        {
            await clock.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            control.Content.TrySetResult(Encoding.UTF8.GetBytes(TestDocuments.OpenApi));
            var publishingThread = await control.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(SpinWait.SpinUntil(() => (publishingThread.ThreadState & ThreadState.WaitSleepJoin) != 0,
                TimeSpan.FromSeconds(1)), "The completed build must be waiting for the publication lock before cancellation.");
            if (callerCancellation) caller.Cancel();
            await control.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { clock.Release.Set(); }

        await warm;
        if (callerCancellation) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        else
        {
            var error = await Assert.ThrowsAsync<SwaggerTenantDocumentException>(() => pending);
            Assert.Equal(SwaggerTenantDocumentFailure.Timeout, error.Failure);
        }
        Assert.Equal(1, store.Count);
        Assert.Equal(2, control.Disposals);
    }

    private sealed class SourceControl
    {
        internal int Disposals;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<byte[]> Content { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<Thread> Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class PublicationSource(SourceControl control) : ISwaggerTenantDocumentSource, IAsyncDisposable
    {
        private bool _cold;
        public Task<byte[]> BuildAsync(SwaggerTenantContext tenant, string name, CancellationToken cancellationToken)
        {
            _cold = tenant.TenantId == "cold";
            if (!_cold) return Task.FromResult(Encoding.UTF8.GetBytes(TestDocuments.OpenApi));
            cancellationToken.Register(() => control.Cancelled.TrySetResult());
            control.Entered.TrySetResult();
            return control.Content.Task;
        }
        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref control.Disposals);
            if (_cold) control.Disposed.TrySetResult(Thread.CurrentThread);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class BlockingClock : TimeProvider, IDisposable
    {
        internal bool BlockNextTimestamp;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ManualResetEventSlim Release { get; } = new();
        public override long GetTimestamp()
        {
            if (BlockNextTimestamp)
            {
                BlockNextTimestamp = false;
                Entered.TrySetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test publication gate was not released.");
            }
            return base.GetTimestamp();
        }
        public void Dispose() => Release.Dispose();
    }
}
