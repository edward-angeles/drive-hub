using Google.Cloud.Firestore;

namespace DriveHub.Services;

internal static class FirestoreValues
{
    public static T Get<T>(
        IDictionary<string, object> data,
        string key,
        T fallback = default!)
    {
        if (!data.TryGetValue(key, out var value) || value is null)
            return fallback;

        return (T)Convert.ChangeType(value, typeof(T));
    }

    public static int? GetNullableInt(
        IDictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out var value) || value is null)
            return null;

        return Convert.ToInt32(value);
    }

    public static DateTime? GetTimestamp(
        IDictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out var value) ||
            value is not Timestamp timestamp)
        {
            return null;
        }

        return timestamp.ToDateTime();
    }
}
