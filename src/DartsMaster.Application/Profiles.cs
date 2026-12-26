namespace DartsMaster.Application;

public sealed record ProfileDto(Guid Id, string Name, DateTimeOffset CreatedAt, bool IsDeleted, Guid? MergedInto);

public interface IProfileService
{
    /// <summary>Selectable profiles sorted by name, without deleted and merged ones.</summary>
    Task<IReadOnlyList<ProfileDto>> ListAsync();

    /// <summary>Deleted and merged profiles.</summary>
    Task<IReadOnlyList<ProfileDto>> ListInactiveAsync();

    Task<ProfileDto> CreateAsync(string name);

    Task RenameAsync(Guid id, string name);

    /// <summary>Moves the profile to the trash.</summary>
    Task DeleteAsync(Guid id);

    /// <summary>Restores a deleted profile or reverts a merge.</summary>
    Task RestoreAsync(Guid id);

    /// <summary>Permanently removes the profile and its data, on other devices as well.</summary>
    Task PurgeAsync(Guid id);

    /// <summary>Attributes all data of <paramref name="source"/> to <paramref name="target"/> from now on.</summary>
    Task MergeAsync(Guid source, Guid target);

    /// <summary>Profile last opened on this device, provided it can still be selected.</summary>
    Task<ProfileDto?> GetLastAsync();

    Task SetLastAsync(Guid id);
}

public enum SettingScope
{
    Global,
    Profile,
    Device,
}

public interface ISettingsService
{
    /// <summary>Stored value as JSON, null if there is none.</summary>
    Task<string?> GetJsonAsync(SettingScope scope, string key, Guid? profileId);

    Task SetJsonAsync(SettingScope scope, string key, string json, Guid? profileId);
}

public static class SettingsExtensions
{
    public static async Task<T?> GetAsync<T>(this ISettingsService settings, SettingScope scope, string key, Guid? profileId = null) =>
        await settings.GetJsonAsync(scope, key, profileId) is { } json ? Json.Read<T>(json) : default;

    public static Task SetAsync<T>(this ISettingsService settings, SettingScope scope, string key, T value, Guid? profileId = null) =>
        settings.SetJsonAsync(scope, key, Json.Write(value), profileId);
}

public interface IMaintenanceService
{
    string DatabasePath { get; }

    /// <summary>Writes a complete copy of the database and returns its path.</summary>
    Task<string> BackupAsync();
}
