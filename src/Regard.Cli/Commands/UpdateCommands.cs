using Regard.Core;
using Regard.Localization;
using Regard.Updates;

namespace Regard.Cli.Commands;

/// <summary>
/// <c>update check</c> / <c>update apply</c>: the same flow as Settings > Updates (Regard.Updates). Only an installed copy (Setup.exe) can update itself;
/// a build from source or the portable zip answers "supported": false. No command opens the database.
/// </summary>
internal static class UpdateCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["update", "check"], "Check GitHub Releases for a newer version of Regard", "update check", CheckAsync,
            NeedsDatabase: false, Examples: ["update check", "update check --json"]);
        yield return new(["update", "settings"], "Show or change the update settings (the daily check, installing without asking)",
            "update settings [--auto-check on|off] [--auto-install on|off]", SettingsAsync,
            ["auto-check", "auto-install"], NeedsDatabase: false, Examples: ["update settings", "update settings --auto-check off", "update settings --auto-install on"]);
        yield return new(["update", "apply"], "Download the newer version and install it when this command ends", "update apply [--yes]", ApplyAsync,
            NeedsDatabase: false, Examples: ["update apply", "update apply --yes"]);
        yield return new(["update", "skip"], "Do not offer the current update again automatically (not possible for a critical update)", "update skip", SkipAsync,
            NeedsDatabase: false, Examples: ["update skip"]);
        yield return new(["update", "remind"], "Stay quiet about updates for 24 hours (\"Remind me later\")", "update remind", RemindAsync,
            NeedsDatabase: false, Examples: ["update remind"]);
    }

    private static UpdatePreferencesStore Store(CliContext ctx)
    {
        // The folder must hold Regard data (like every other command): a typo in --data-dir must not leave an updates.json in a new folder.
        var check = DataFolderGuard.Check(ctx.Globals.Demo, ctx.Globals.DataDir, ctx.Globals.Create, ctx.Env.GetEnv);
        if (check.Problem != null) throw new CliFailure(check.Problem);
        return UpdatePreferencesStore.ForDataDir(check.Location.DataDir);
    }

    private static bool OnOff(string value, string messageKey) => value.ToLowerInvariant() switch
    {
        "on" or "true" or "yes" or "1" => true,
        "off" or "false" or "no" or "0" => false,
        _ => throw new UsageException(Loc.Format(messageKey, value)),
    };

    /// <summary>Shows or sets the update switches (the same <c>updates.json</c> in the data folder that Settings > Updates uses).</summary>
    private static Task<int> SettingsAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var store = Store(ctx);
        if (ctx.Opt("auto-check") is { } check) { var on = OnOff(check, "Cli.Update.AutoCheckValue"); store.Update(p => p with { AutoCheck = on }); }
        if (ctx.Opt("auto-install") is { } install) { var on = OnOff(install, "Cli.Update.AutoInstallValue"); store.Update(p => p with { AutoInstall = on }); }
        var prefs = store.Load();
        return Task.FromResult(ctx.Emit(new
        {
            autoCheck = prefs.AutoCheck, autoInstall = prefs.AutoInstall, lastCheckUtc = prefs.LastCheckUtc, lastFoundVersion = prefs.LastFoundVersion,
            skippedVersion = prefs.SkippedVersion, remindAfter = prefs.RemindAfter,
        },
            () =>
            {
                ctx.Line(Loc.Get("Cli.Update.AutoCheck") + Loc.Get(prefs.AutoCheck ? "Cli.On" : "Cli.Off"));
                ctx.Line(Loc.Get("Cli.Update.AutoInstall") + Loc.Get(prefs.AutoInstall ? "Cli.On" : "Cli.Off"));
                ctx.Line(Loc.Get("Cli.Update.LastCheck") + (prefs.LastCheckUtc is { } t ? CliOutput.DateTime(t.ToLocalTime()) : Loc.Get("Cli.Update.Never")));
                if (prefs.SkippedVersion is { } skipped) ctx.Line(Loc.Format("Cli.Update.SkippedVersion", skipped));
            }));
    }

    /// <summary>"Skip this version" of the window: looks for the current update and remembers it. A critical update cannot be skipped.</summary>
    private static async Task<int> SkipAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var store = Store(ctx);
        var client = UpdateClientFactory.Create();
        if (!client.IsInstalled) throw new CliFailure(Loc.Get("Cli.Update.NotInstalled"));
        var coordinator = new UpdateCoordinator(client, store);
        await coordinator.CheckAsync(manual: true);
        if (coordinator.State == UpdateState.Failed) throw new CliFailure(Loc.Get("Cli.Update.CheckFailed") + coordinator.Error);
        if (coordinator.Offer is not { } offer) throw new CliFailure(Loc.Get("Cli.Update.NothingToSkip"));
        if (!coordinator.SkipVersion()) throw new CliFailure(Loc.Format("Cli.Update.CriticalNoSkip", offer.Version));
        return ctx.Emit(new { skippedVersion = offer.Version }, () => ctx.Line(Loc.Format("Cli.Update.Skipped", offer.Version)));
    }

    /// <summary>"Remind me later" of the window: no automatic prompt for 24 hours.</summary>
    private static Task<int> RemindAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var store = Store(ctx);
        var prefs = store.Update(p => UpdatePolicy.Remind(p, DateTimeOffset.UtcNow));
        return Task.FromResult(ctx.Emit(new { remindAfter = prefs.RemindAfter },
            () => ctx.Line(Loc.Format("Cli.Update.Reminder", CliOutput.DateTime(prefs.RemindAfter!.Value.ToLocalTime())))));
    }

    private static async Task<int> CheckAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var client = UpdateClientFactory.Create();
        if (!client.IsInstalled)
            return ctx.Emit(new { supported = false, currentVersion = CliEntry.Version, updateAvailable = false },
                () => ctx.Line(Loc.Get("Cli.Update.NotInstalled") + " " + Loc.Get("Cli.Update.DownloadFrom") + " https://github.com/hugsystems/regard/releases"));
        try
        {
            var offer = await client.CheckAsync(CancellationToken.None);
            if (offer is null)
                return ctx.Emit(new { supported = true, currentVersion = client.CurrentVersion, updateAvailable = false },
                    () => ctx.Line(Loc.Format("Cli.Update.UpToDate", client.CurrentVersion)));
            // "Skip this version" only quiets the automatic prompt; a check by hand still reports the update and says it was skipped.
            var skipped = !offer.Critical && DataFolderGuard.Check(ctx.Globals.Demo, ctx.Globals.DataDir, ctx.Globals.Create, ctx.Env.GetEnv) is { Problem: null } found
                && string.Equals(UpdatePreferencesStore.ForDataDir(found.Location.DataDir).Load().SkippedVersion, offer.Version, StringComparison.OrdinalIgnoreCase);
            return ctx.Emit(new
            {
                supported = true, currentVersion = offer.CurrentVersion, updateAvailable = true, latestVersion = offer.Version, critical = offer.Critical, skipped,
                notes = offer.Notes.Select(n => new { version = n.Version, text = ReleaseNotes.ToPlainText(n.Markdown) }).ToList(),
            }, () =>
            {
                ctx.Line(Loc.Format("Cli.Update.Available", offer.Version, offer.CurrentVersion));
                if (offer.Critical) ctx.Line(Loc.Get("Cli.Update.Critical"));
                if (skipped) ctx.Line(Loc.Get("Cli.Update.SkippedNote"));
                foreach (var n in offer.Notes) { ctx.Line(); ctx.Line(n.Version); ctx.Line(ReleaseNotes.ToPlainText(n.Markdown)); }
                ctx.Line();
                ctx.Line(Loc.Get("Cli.Update.InstallWith"));
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliFailure(Loc.Get("Cli.Update.CheckFailed") + ex.Message);
        }
    }

    private static async Task<int> ApplyAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var client = UpdateClientFactory.Create();
        if (!client.IsInstalled) throw new CliFailure(Loc.Get("Cli.Update.NotInstalled"));
        try
        {
            var offer = await client.CheckAsync(CancellationToken.None);
            if (offer is null)
                return ctx.Emit(new { updated = false, currentVersion = client.CurrentVersion }, () => ctx.Line(Loc.Format("Cli.Update.UpToDate", client.CurrentVersion)));

            // The update replaces the program files. A running Regard window would be cut off: ask for --yes (exit code 3, nothing changed).
            var layout = InstallLayout.FromBaseDirectory(AppContext.BaseDirectory);
            if (!ctx.Globals.Yes && SystemProcessStopper.CountOthersUnder(layout.RootDir) > 0)
                throw new ConfirmationRequiredException(Loc.Get("Cli.Update.Running"));

            var last = -1;
            await client.DownloadAsync(offer, percent =>
            {
                if (ctx.Json || percent / 10 == last / 10) return;
                last = percent;
                ctx.Err.WriteLine(Loc.Format("Cli.Update.Downloading", offer.Version, percent));
            }, CancellationToken.None);
            // The installer starts when this process has ended. The new version starts only if the app was running.
            client.ApplyAfterExit(offer, restart: false);
            return ctx.Emit(new { updated = true, currentVersion = offer.CurrentVersion, latestVersion = offer.Version },
                () => ctx.Line(Loc.Format("Cli.Update.WillInstall", offer.Version)));
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ConfirmationRequiredException or CliFailure))
        {
            throw new CliFailure(Loc.Get("Cli.Update.Failed") + ex.Message);
        }
    }
}
