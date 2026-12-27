# Install progress check

With the pinned Imcodec submodule initialized, copy the checkout's type dump from data/typedump into submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput, then run:

    dotnet run --project tools/install-progress-check/InstallProgressCheck.csproj -p:ImlightEdition=Manager -p:Version=1.2.3

The check uses disposable synthetic folders and the compiled manager. It tests the cross-process stdout progress snapshots, null/malformed/decreasing events, elapsed time, completed copy-file decisions and recovery, actual --apply-update version rejection, and rate limiting on 20,000 decisions. Avalonia headless renders use the actual control at wide and minimum sizes. No native desktop window is shown; no installed manager, live server or Documents backups are touched.
