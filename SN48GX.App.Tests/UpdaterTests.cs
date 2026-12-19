// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Threading.Tasks;
using Xunit;

namespace SN48GX.App.Tests;

/// <summary>The updater, as far as it can be tried without an installed copy.</summary>
public class UpdaterTests
{
    [Fact]
    public void ReleaseNotesAreShownAsPlainText()
    {
        var notes = Updater.PlainNotes("### Improved\r\n- The `√x` legend is **heavier**.\n- Two.\n\n### Fixed\n* Three.\n");
        Assert.Equal("Improved\n  • The √x legend is heavier.\n  • Two.\n\nFixed\n  • Three.", notes);
        Assert.Equal("", Updater.PlainNotes(null));
        Assert.Equal("", Updater.PlainNotes("  \n"));
    }

    [Fact]
    public async Task ACopyThatWasNotInstalledHasNothingToUpdate()
    {
        // The tests run from a build folder, like a copy run with dotnet run.
        var updater = new Updater();
        Assert.False(updater.IsAvailable);
        Assert.Equal(UpdateOutcome.Current, await updater.Check());
        Assert.Null(updater.ReadyVersion);
        updater.ApplyOnExit();
    }
}
