# CircuitMaker 2

CircuitMaker 2.3 uses the same SDK generation as AD17 (**x86 / .NET Framework 4.8**, DevExpress 15.2), so it is a variant of the AD17 build. The differences are:

- The dialogs use CircuitMaker's own dark controls. The XAML files are shared by all builds; `EasyEDA-Loader.csproj` replaces the control names while building this variant.
- CircuitMaker ships Newtonsoft.Json 9, so the plugin is built against 9.0.1 and does not bundle the library.

**Status:** tested in CircuitMaker 2.3.0 under Wine. Search, previews, part details, and importing symbols and footprints (RP2040, NE555DR) and placing them in a schematic work. Manufacturer Part Search does not work: its window opens, but Altium's supplier search returns an error in CircuitMaker. Use CircuitMaker's own part search instead.

Build on Windows, or with the .NET SDK on macOS:

```powershell
.\Build.ps1 -CircuitMaker -AltiumInstallDir 'C:\Program Files (x86)\Altium\CM2'
```

```sh
dotnet build EasyEDA-Loader/EasyEDA-Loader.csproj -c Release -p:CircuitMaker=true \
  "-p:AltiumInstallDir=/path/to/Program Files (x86)/Altium/CM2"
```

Close CircuitMaker and copy `EasyEDA-Loader.dll`, `.dll.config`, `.Ins` and `.rcs` from `EasyEDA-Loader/bin/circuitmaker/Release` into its `System` folder. The packaging and deployment scripts and the Windows installer do not support CircuitMaker yet.

The command is `EasyEDA-Loader:EasyEDARun`.
