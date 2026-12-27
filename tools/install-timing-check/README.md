# Installer phase timing checks

Run the compiled manager's installer controls with:

```sh
dotnet run --project tools/install-timing-check -c Release -p:ImlightEdition=Manager
```

The controls use fresh synthetic install folders and a synthetic publish child for the actual staging/fresh-install orchestration. No actual server, manager window, or game files are used. The Windows-only locked-file control exercises pending cleanup failure. The test runner never makes a real before-update backup in Documents.

For a representative many-small-file installation benchmark:

```sh
dotnet run --project tools/install-timing-check -c Release -p:ImlightEdition=Manager -- --benchmark 21000
```

The benchmark generates synthetic 2–12 KiB data files (1% changed and a small number of simulated custom edits/deletions), runs the actual `InstallPendingServer` under `UpdateLock`, and verifies the resulting files. Fixture creation/teardown are outside the reported install time. It does not include compiling, real backup, running-server handoff or restarting the manager. The timings are observations, not performance pass/fail thresholds.

During ordinary updates, `setup-log.txt` now reports measured milliseconds for backup, running-server sorting, copy/compare, shipped-history load/save, configuration merge, completion markers, cleanup, staging and app/shortcut installation. Failed phases are labelled as failed. The existing synchronous cleanup and recovery order is unchanged; no deferred files or cleanup jobs are introduced.
