// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System;
using System.Linq;
using System.Threading.Tasks;
using Velopack;

namespace SN48GX.App;

/// <summary>What looking for an update came to.</summary>
internal enum UpdateOutcome
{
    /// <summary>This is the newest version.</summary>
    Current,
    /// <summary>A newer version is downloaded and waiting to be put in place.</summary>
    Ready,
    /// <summary>The feed couldn't be read or the download failed.</summary>
    Failed,
}

/// <summary>
/// Finds newer versions in the release feed, downloads them, and puts them in place once
/// the calculator has closed. It works only in a copy put there by the installer: a copy
/// run from a build folder has nothing to update.
/// </summary>
internal sealed class Updater
{
    /// <summary>Where release.ps1 publishes.</summary>
    private const string Feed = "https://downloads.sn48gx.com/windows";

    private readonly UpdateManager? manager;
    private VelopackAsset? ready;
    private Task<UpdateOutcome>? looking;

    public Updater()
    {
        try
        {
            // SN48GX_UPDATE_FEED names another feed, a folder or an address, for trying an
            // update before it is published.
            var feed = Environment.GetEnvironmentVariable("SN48GX_UPDATE_FEED");
            manager = new UpdateManager(string.IsNullOrWhiteSpace(feed) ? Feed : feed);
            ready = manager.UpdatePendingRestart;
        }
        catch (Exception)
        {
            // Without a working update manager the calculator still works; it just stays as it is.
            manager = null;
        }
    }

    /// <summary>Whether this copy can be updated.</summary>
    public bool IsAvailable => manager is { IsInstalled: true };

    /// <summary>The version downloaded and waiting, if any.</summary>
    public string? ReadyVersion => ready?.Version.ToString();

    /// <summary>What is new in the waiting version, as plain text.</summary>
    public string ReadyNotes => PlainNotes(ready?.NotesMarkdown);

    /// <summary>Why the last look failed.</summary>
    public string? Failure { get; private set; }

    /// <summary>Whether the calculator should start again once the update is in place.</summary>
    public bool RestartAfterwards { get; set; }

    /// <summary>Raised on the calling thread's context when a version becomes ready.</summary>
    public event Action? BecameReady;

    /// <summary>Looks for a newer version and downloads it. Two looks at once share one answer.</summary>
    public Task<UpdateOutcome> Check() => looking is { IsCompleted: false } ? looking : looking = Look();

    private async Task<UpdateOutcome> Look()
    {
        if (manager is not { IsInstalled: true }) return UpdateOutcome.Current;
        try
        {
            var found = await manager.CheckForUpdatesAsync();
            if (found == null) return ready == null ? UpdateOutcome.Current : UpdateOutcome.Ready;
            await manager.DownloadUpdatesAsync(found);
            ready = found.TargetFullRelease;
            Failure = null;
            BecameReady?.Invoke();
            return UpdateOutcome.Ready;
        }
        catch (Exception failure)
        {
            Failure = failure.Message;
            return UpdateOutcome.Failed;
        }
    }

    /// <summary>
    /// Called as the app ends: hands a waiting version to the installer's updater, which
    /// waits for this process to go and then swaps the new version in.
    /// </summary>
    public void ApplyOnExit()
    {
        if (manager == null || ready == null) return;
        try
        {
            manager.WaitExitThenApplyUpdates(ready, silent: !RestartAfterwards, restart: RestartAfterwards);
        }
        catch (Exception)
        {
            // It is tried again at the next launch.
        }
    }

    /// <summary>Release notes are kept as Markdown; a message box shows only plain text.</summary>
    internal static string PlainNotes(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var lines = markdown.ReplaceLineEndings("\n").Split('\n').Select(line =>
        {
            var text = line.TrimEnd();
            var trimmed = text.TrimStart();
            if (trimmed.StartsWith('#')) return trimmed.TrimStart('#').Trim();
            if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ")) return "  • " + trimmed[2..].Trim();
            return text;
        });
        return string.Join("\n", lines).Replace("**", "").Replace("`", "").Trim();
    }
}
