# N1f decisions: the BIMRadar ribbon tab in Navisworks (#55)

Seen live in Navisworks Manage 2024: the plugin loaded and the pipe worked, but Start, Stop and Status sat on the generic
"Tool add-ins 1" tab with the default icon.

- One `CommandHandlerPlugin` (`RibbonCommands`) replaces the three `AddInPlugin` commands. Tab **BIMRadar**
  (`ID_BIMRadarTab`), panel **MCP**, three large buttons. The auto-start `EventWatcherPlugin` is unchanged.
- `CanExecuteCommand` is not overridden and `CallCanExecute` / `LoadForCanExecute` are not set: the buttons are always
  available, and the plugin then does not depend on the shape of `CommandState`.
- Texts, icons and tooltips come from the attributes; `BIMRadar.Mcp.xaml` gives the layout.
- Icons: the Revit plug design and palette, male plug blue (Start), orange (Stop, no sparks), slate (Status), 16 and
  32 px, drawn by `python tools/icons/make_plug_icon.py --navisworks`.

## Files in each year's plugin folder (`Contents\v19` ... `v24`)

```
BIMRadar.Mcp.Navisworks.dll
BIMRadar.Mcp.xaml              (copy, for a lookup that misses the language folder)
en-US\BIMRadar.Mcp.xaml
en-US\BIMRadar.Mcp.name
Images\{start,stop,status}{16,32}.png
```

Our understanding (to verify) is that Navisworks looks for the layout file in the UI language folder beside the plugin
DLL, falling back to `en-US`, and resolves the icon paths of `CommandAttribute` against the DLL's folder. The second copy
of the XAML in the DLL folder is a cheap guard in case the lookup differs; remove it once a live check shows which is read.

The sources are in `src/BIMRadar.Mcp.Navisworks/Ribbon/`. `build-navisworks.ps1` copies them and fails if any is missing;
`package.ps1` checks again. `--install-navisworks` now copies subfolders of a year's folder (it copied only the top files,
which would have dropped the ribbon from every installed bundle).
