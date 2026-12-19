using System.Text.Json;
using StackExchange.Redis;

/// <summary>每个实例独立读取同一条流，避免共享消费组将广播变为负载均衡。</summary>
public sealed class RedisInvalidationStream<T>(Func<IDatabase> database, string key, Func<T, bool> apply,
    Action clear, ILogger logger)
    : BackgroundService where T : class
{
    private const int History = 512;
    private RedisValue? _cursor;

    public Task SendAsync(T message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return database().StreamAddAsync(key, "json", JsonSerializer.Serialize(message), maxLength: History);
    }

    /// <summary>仅由一个读循环调用。游标指向上次已经处理的最后一条记录。</summary>
    public async Task ReadPendingAsync()
    {
        // XRANGE 包含起点。游标消失说明历史已不完整，无法再逐键补偿。
        var entries = await database().StreamRangeAsync(key, minId: _cursor, count: History);
        if (_cursor.HasValue ? entries.Length == 0 || entries[0].Id != _cursor : entries.Length == History)
        {
            clear();
            _cursor = null;
            logger.LogWarning("Redis invalidation history is incomplete; local snapshots cleared.");
        }
        foreach (var entry in entries)
        {
            if (entry.Id == _cursor) continue;
            try
            {
                apply(JsonSerializer.Deserialize<T>(entry["json"].ToString()) ?? throw new JsonException());
            }
            catch (Exception error) when (error is JsonException or ArgumentException)
            {
                logger.LogWarning("Skipping invalid Redis notification {EntryId}.", entry.Id);
            }
            _cursor = entry.Id;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            try { await ReadPendingAsync(); }
            catch (Exception error) when (error is RedisConnectionException or RedisTimeoutException)
            {
                logger.LogWarning("Redis unavailable. Will resume from the last processed notification.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
