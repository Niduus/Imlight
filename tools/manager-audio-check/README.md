# Manager audio checks

Run from the repository root with .NET 10:

```powershell
dotnet run --project tools/manager-audio-check/ManagerAudioCheck.csproj
```

The portable headless fixture links the production audio classes and embeds the actual bundled sound assets. It checks all 37 PCM16 WAVs against the CC0 manifest, default preferences, cue routing, pitch and furniture variation, bounded polyphonic mixing, mute, persistence, origin-aware pointer/key input, asynchronous toggle acceptance and rejection, responsive preview-row layout, and mocked WinMM lifecycle failures. It does not play hardware audio, read any installed-manager files, create a visible native window, or start a server. The compositor, actual driver performance, listening comfort and assistive-technology toggles still require Windows QA.

Main-group expand/collapse has the soft optional navigation cue. Chapter selection retains the themed cue identity. The audio-only observer checks pointer/key origin for generic toggle feedback; explicit delayed commit tracking is wired to randomizer, die-delete, trainer/battle setting arrays and live patches. Other asynchronous action sites do not have guaranteed final-state/rollback coverage. The asset catalog also exposes the Complete and Workspace Reveal samples in its previewer; automatic install-complete and redesigned drawer-reveal triggers need the corresponding upstream UI features and are not included here.

The sound provenance file distinguishes original recordings from official high-quality Freesound previews. All bundled prepared WAVs are hash checked; no network fetch or account is needed to run these tests.
