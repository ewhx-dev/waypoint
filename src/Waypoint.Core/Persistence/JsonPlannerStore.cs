using System.Text.Json;
using System.Text.Json.Serialization;
using Waypoint.Core.Domain;

namespace Waypoint.Core.Persistence;

public sealed class JsonPlannerStore
{
    public const int CurrentSchemaVersion = 1;
    private const int LockAttempts = 100;

    private static readonly JsonSerializerOptions SerializerOptions = CreateSerializerOptions();

    private readonly string _filePath;
    private readonly string _lockPath;

    public JsonPlannerStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
        _lockPath = _filePath + ".lock";
    }

    public async Task<T> ReadAsync<T>(
        Func<Planner, T> query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var fileLock = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
        var planner = await LoadAsync(cancellationToken).ConfigureAwait(false);
        return query(planner);
    }

    public async Task<T> UpdateAsync<T>(
        Func<Planner, T> update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        await using var fileLock = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
        var planner = await LoadAsync(cancellationToken).ConfigureAwait(false);
        var result = update(planner);
        await SaveAsync(planner, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<FileStream> AcquireLockAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath)
            ?? throw new InvalidOperationException("The data file must have a parent directory.");
        Directory.CreateDirectory(directory);

        IOException? lastError = null;
        for (var attempt = 0; attempt < LockAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return new FileStream(
                    _lockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.Asynchronous);
            }
            catch (IOException exception) when (attempt < LockAttempts - 1)
            {
                lastError = exception;
                var delayMilliseconds = Math.Min(10 + attempt * 5, 100);
                await Task.Delay(delayMilliseconds, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException(
            $"Could not acquire the planner data lock for '{_filePath}' after {LockAttempts} attempts.",
            lastError);
    }

    private async Task<Planner> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return new Planner();
        }

        await using var stream = new FileStream(
            _filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        var snapshot = await JsonSerializer.DeserializeAsync<PlannerSnapshot>(
            stream,
            SerializerOptions,
            cancellationToken).ConfigureAwait(false);

        if (snapshot is null)
        {
            throw new InvalidDataException("The planner data file is empty or does not contain a valid snapshot.");
        }

        try
        {
            return snapshot.ToPlanner();
        }
        catch (PlannerException exception)
        {
            throw new InvalidDataException("The planner data file contains invalid work items.", exception);
        }
    }

    private async Task SaveAsync(Planner planner, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath)
            ?? throw new InvalidOperationException("The data file must have a parent directory.");
        Directory.CreateDirectory(directory);

        var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    PlannerSnapshot.From(planner),
                    SerializerOptions,
                    cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }
}
