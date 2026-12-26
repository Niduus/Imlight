# Install progress check

With the pinned Imcodec submodule initialized, copy the checkout's type dump from `data/typedump` into `submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput`, then run:

```powershell
dotnet run --project tools/install-progress-check/InstallProgressCheck.csproj -p:ImlightEdition=Manager -p:Version=1.2.3
```

The check uses disposable synthetic folders and the compiled manager. It checks file decisions and recovery, the `--apply-update` version rejection, and the actual progress window using Avalonia's headless platform. It does not apply an update to an installed manager, create a backup in Documents, or interact with a server.
