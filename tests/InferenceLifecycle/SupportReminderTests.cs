using ALHProMobile.Services;

internal static class SupportReminderTests
{
    internal static void Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        long day = SupportReminder.NextAllowed(now, false);
        long week = SupportReminder.NextAllowed(now, true);
        check(day - now.ToUnixTimeSeconds() == 86400 && week - now.ToUnixTimeSeconds() == 7 * 86400,
            "Postpone for 24 hours or 7 days after QR engagement");
        var saved = new GallerySaver.SavedMedia("content://photo/1", "image/png", true);
        var batch = new BatchResult("", 2, 0, 0, new[] { saved, saved });
        var policy = new SupportReminder();
        int count = policy.Complete(batch, 2, 0);
        check(count == 1 && policy.Pending == 0, "Multiple outputs are one success");
        foreach (var skipped in new[] {
            batch with { Done = 1 }, batch with { Failed = 1 }, batch with { Stopped = 1 },
            batch with { Outputs = null }, batch with { Outputs = new[] {saved} } })
            check(policy.Complete(skipped, 2, 2) == 2 && policy.Pending == 0,
                "Failed, cancelled or incomplete publication counted");
        policy = new SupportReminder();
        count = policy.Complete(batch, 2, count);
        check(count == 2 && policy.Pending == 0, "Restore the successful batch count");
        count = policy.Complete(batch, 2, count);
        long first = policy.Pending;
        check(count == 0 && first > 0, "Third success opens exactly one chance");
        int draws = 0;
        bool Miss() { draws++; return false; }
        bool Hit() { draws++; return true; }
        check(!policy.Claim(first, day, day, Miss) && !policy.Claim(first, day, day, Hit) && draws == 1,
            "Miss must not reroll on status polling");
        policy.Complete(batch, 2, 2);
        check(!policy.Claim(policy.Pending, week - 1, week, Hit) && draws == 1, "No draw inside cooldown");
        policy.Complete(batch, 2, 2);
        long latest = policy.Pending;
        check(!policy.Claim(first, week, week, Hit) && policy.Claim(latest, week, week, Hit) &&
              !policy.Claim(latest, week, week, Hit) && draws == 2, "One claim at expiry and no stale replays");
        policy.Complete(batch, 2, 2);
        latest = policy.Pending;
        policy.Clear();
        check(!policy.Claim(latest, week, day, Hit), "A new job expires the old reminder");
    }
}
