using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OsitoPolar.IAM.Service.Application.Internal.OutboundServices;

/// <summary>Bound from the "TwoFactor" configuration section.</summary>
public class TwoFactorSettings
{
    /// <summary>When true, verify-2fa needs the challenge token issued by sign-in (default false: legacy frontends keep working).</summary>
    public bool RequireChallenge { get; set; } = false;
    public int MaxFailedAttempts { get; set; } = 5;
    public int AttemptWindowMinutes { get; set; } = 10;
    public int ChallengeMinutes { get; set; } = 5;
}

/// <summary>
/// Protects verify-2fa against brute force: short-lived signed challenge token (proves the password step
/// was passed) plus a per-user failed-attempt limiter. In-memory limiter: per replica, resets on restart.
/// </summary>
public class TwoFactorGuard
{
    private readonly TwoFactorSettings _settings;
    private readonly byte[] _key;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, List<DateTimeOffset>> _failures = new();

    public TwoFactorGuard(TwoFactorSettings settings, string secret, TimeProvider? clock = null)
    {
        _settings = settings;
        _key = Encoding.UTF8.GetBytes(secret);
        _clock = clock ?? TimeProvider.System;
    }

    public bool RequireChallenge => _settings.RequireChallenge;

    // ---------- challenge token ----------

    public string IssueChallenge(string username)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            u = Normalize(username),
            exp = _clock.GetUtcNow().AddMinutes(_settings.ChallengeMinutes).ToUnixTimeSeconds()
        });
        return $"{B64(payload)}.{B64(Sign(payload))}";
    }

    public bool ValidateChallenge(string? token, string username)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        var parts = token.Split('.');
        if (parts.Length != 2) return false;
        try
        {
            var payload = FromB64(parts[0]);
            if (!CryptographicOperations.FixedTimeEquals(Sign(payload), FromB64(parts[1]))) return false;
            using var doc = JsonDocument.Parse(payload);
            var u = doc.RootElement.GetProperty("u").GetString();
            var exp = doc.RootElement.GetProperty("exp").GetInt64();
            return u == Normalize(username) && _clock.GetUtcNow().ToUnixTimeSeconds() < exp;
        }
        catch
        {
            return false;
        }
    }

    // ---------- attempt limiter ----------

    public bool IsBlocked(string username)
    {
        var list = _failures.GetOrAdd(Normalize(username), _ => new List<DateTimeOffset>());
        lock (list)
        {
            Prune(list);
            return list.Count >= _settings.MaxFailedAttempts;
        }
    }

    public void RecordFailure(string username)
    {
        var list = _failures.GetOrAdd(Normalize(username), _ => new List<DateTimeOffset>());
        lock (list)
        {
            Prune(list);
            list.Add(_clock.GetUtcNow());
        }
    }

    public void Reset(string username) => _failures.TryRemove(Normalize(username), out _);

    public int RetryAfterSeconds => _settings.AttemptWindowMinutes * 60;

    private void Prune(List<DateTimeOffset> list)
    {
        var cutoff = _clock.GetUtcNow().AddMinutes(-_settings.AttemptWindowMinutes);
        list.RemoveAll(t => t <= cutoff);
    }

    private byte[] Sign(byte[] payload)
    {
        using var h = new HMACSHA256(_key);
        return h.ComputeHash(Encoding.UTF8.GetBytes("2fa-challenge|").Concat(payload).ToArray());
    }

    private static string Normalize(string username) => (username ?? "").Trim().ToLowerInvariant();
    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] FromB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
