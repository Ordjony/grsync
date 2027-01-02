# git-repo-sync (`grsync`)

Keep a set of local git repositories up to date. Put repos into groups, then fast-forward a whole group — or everything — with one command, from the shell or from a terminal UI.

## Install

As a .NET tool (requires the .NET 11 runtime):

```sh
dotnet tool install -g Ordjony.GRSync
```

## Usage

```sh
grsync add ~/src/my-repo --group work --group ui   # add a repo, optionally to groups
grsync add ~/dotfiles --name dots                  # name defaults to the folder name
grsync add ~/src/some-repo --branch main           # pull only while main is checked out
grsync scan ~/src                                  # add repos in immediate subfolders
grsync scan ~/src --recursive                      # also scan deeper subfolders (-r)
grsync scan ~/src --recursive --exclude-dir .Worktrees
grsync scan ~/src -r --exclude-dir .Worktrees --exclude-dir vendor
grsync scan ~/src --group work --branch main       # set the group (-g) and branch (-b) for new entries
grsync list [--group work]                         # show repos
grsync group add dots home                         # put a repo in more groups
grsync group remove my-repo ui
grsync group list
grsync branch my-repo develop                      # set the branch to pull into
grsync branch my-repo --clear                      # pull into whatever is checked out again
grsync disable dots                                # keep it listed, leave it out of syncs
grsync enable dots
grsync remove dots                                 # removes it from the list, not from disk

grsync sync                                        # sync every enabled repo
grsync sync work --parallel 4 --timeout 60         # sync one group
grsync sync --force                                # switch repos to their configured branch first (-f)

grsync                                             # open the terminal UI (same as `grsync tui`)
```

`--exclude-dir <name>` skips matching subfolders and their contents by exact folder name for this scan only. Repeat it for multiple names. Existing entries are not removed.

`grsync scan` skips repository paths that are already listed. When several repositories share a folder name, scan adds a numeric suffix to give each a unique name. Recursive scans skip directory symlinks and Git metadata.

`grsync sync` runs `git pull --ff-only` in each repo. It skips a repo, leaving it untouched, when the folder is missing, it is not a git repository, HEAD is detached, the branch has no upstream, or tracked files have uncommitted changes. A branch that has diverged from its upstream is reported as failed.

A repo with a `branch` set is pulled only while that branch is checked out. On any other branch, or with HEAD detached, sync runs `git fetch` instead and reports the repo as fetched, leaving the working tree alone.

With `--force` (`-f`), sync switches such a repo to its configured branch and then pulls, creating the local branch from the remote one if needed. It never discards work: a repo with uncommitted changes to tracked files is fetched but skipped, and stays on its current branch. Repos without a `branch` set are synced as usual.

Exit codes: `0` success (skipped repos included), `1` at least one repo failed to sync, `2` invalid input.

### Terminal UI

| Key | Action |
| --- | --- |
| Tab | Switch focus between the Groups and Repos panes |
| F2 | Add a repo |
| Space | Mark or unmark the current repo (marked rows stay highlighted in cyan) |
| F3 | Edit groups and branch |
| F4 | Enable or disable repos |
| F5 | Sync all enabled repos in the selected group |
| F6 | Sync the current repo |
| Del | Delete a character in the search field, or remove repos after confirmation when not editing the query |
| `/` | Open or edit the repository search |
| Enter | Apply the edited filter, or clear it if there were no further edits |
| Esc | Clear the search and close the search bar |
| Ctrl+C | Quit |

Press `/` from either pane to open a search bar above the repo list. It filters the current group as you type, matching any part of the repository name without regard to case. Press Enter to close the bar and navigate the filtered results; the active query appears as `‹/query›` in the Repos title. When search is active, `Esc Clear search` replaces `/ Search` in the footer. Press Esc to clear the filter, or press Enter again in the repo list. Pressing `/` again reopens the existing query without selecting it; Enter without making any edits also clears it. Leaving the search field, for example by switching panes, closes the field without clearing the filter. On narrow terminals the footer shows fewer shortcuts, but their keys still work.

F3, F4, and Del act on marked repos, or on the current row if none are marked. Search clears marks from rows it hides. Changing the group filter or saving a bulk edit clears all marks. Bulk F3 adds groups without replacing existing ones and sets the sync branch only if you enter one. Bulk F4 turns all marked repos off if any are on; if all are off, it turns them all on. Search does not mark its results. F5 ignores search and marks: **All repos** syncs every enabled repo, **No groups** syncs only enabled repos without a group, and a custom group syncs its enabled members. F6 still targets the current row.

## Repo list

The list is a JSON file you can also edit by hand:

- `--config <file>` if given, else
- `$GRS_CONFIG` if set, else
- `%APPDATA%\grsync\repos.json` on Windows, `$XDG_CONFIG_HOME/grsync/repos.json` (default `~/.config/grsync/repos.json`) elsewhere.

```json
{
  "repos": [
    { "name": "my-repo", "path": "/home/me/src/my-repo", "groups": [ "work", "ui" ], "enabled": true },
    { "name": "some-repo", "path": "/home/me/src/some-repo", "groups": [ "work" ], "enabled": true, "branch": "main" }
  ]
}
```

Every change re-reads the file under a lock and writes it atomically, so hand edits and a running TUI don't overwrite each other.

## Build

Requires the .NET 11 SDK.

```sh
dotnet test
dotnet pack src/GitRepoSync.Cli -c Release -o artifacts/nupkg
```

### Native AOT

Publish a standalone executable for your platform with the [.NET Native AOT prerequisites](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/#prerequisites) installed. This example targets Linux x64. Use the runtime identifier for your platform.

```sh
dotnet publish src/GitRepoSync.Cli -c Release -r linux-x64 -p:PublishAot=true -o artifacts/native/linux-x64
./artifacts/native/linux-x64/grsync --version
```

The native executable includes the .NET runtime. The standard `dotnet pack` command builds the framework-dependent NuGet tool package.
