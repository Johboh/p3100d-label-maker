# P3100D label maker

Turns a bill of materials (BOM) into labels for your SMD component boxes, and prints them on a **Phomemo P3100D** Bluetooth label maker with 12 mm continuous tape.
All labels are printed as one strip, so you only lose the blank tape at the ends once.

![SMD component boxes with printed labels](docs/photo-boxes.jpg)

![Component labels with cutting lines](docs/screenshot-labels.png)

- Imports BOMs from KiCad, JLCPCB, PCBWay, DigiKey and similar CSV files
- You choose what goes on each of the three lines, with suggestions already filled in
- Identical parts share one label, also across several BOMs
- Every label can be edited: text, font, size, bold, fixed length and copies
- Cutting lines between the labels, or around all of them
- Preview of the whole strip, with its length
- Scan for printers, pick one, and see whether it is connected
- Asks before it prints a long strip
- Two versions: a web page for Chrome and Edge, and one small Windows `.exe`. Nothing to install.

![Choosing what to print from a BOM](docs/screenshot-bom.png)

## Web version

Open [johboh.github.io/p3100d-label-maker](https://johboh.github.io/p3100d-label-maker/) in Chrome or Edge on a computer, or in Chrome on Android.
It does not work on iPhone or iPad.

1. Pair the P3100D in the Bluetooth settings of your computer or phone. This is needed once.
2. Click **Connect** and pick the printer in the browser's list. The page remembers it.
3. Import a BOM or add labels, check the preview and click **Print**.

Your files are not sent anywhere: the page has no server, and your label list is only kept in your browser.
The rest of this file is about the Windows version, but the BOM import, label lists and settings work the same way.

## Windows version

Get `LabelPrinter.exe` from the [latest release](https://github.com/Johboh/p3100d-label-maker/releases/latest).
It can be anywhere on your PC. Your settings, including the last printer, are saved in `%LOCALAPPDATA%\P3100DLabelMaker`.

The program is not signed, so Windows may warn you the first time you start it.

## Use

1. Switch the printer on, and close the Phomemo phone app if it is connected.
2. Click **Scan**, pick your printer and click **Connect**. The app remembers the printer for next time.
3. Click **Import BOM...** and choose what goes on each line, or type your own labels in the list.
4. Set the space between labels and the cutting lines: none, between the labels, or everywhere, which adds a line before the first and after the last label.
5. Check the preview and the length, then click **Print**. If the printer is not connected, the app connects first.

The app asks before it uses 30 cm of tape or more. Click **Disconnect** when you want to use the printer from your phone.

A printer that is switched off can still show up in the scan, because Windows remembers it.

Each print also uses about 5 cm of blank tape: roughly 2.5 cm before the first label and 2.5 cm after the last one.

## BOM files

The app finds the columns by their headings, so the usual exports work as they are:

| From | Used for the labels |
|---|---|
| KiCad (schematic or board BOM) | Value, Description, Footprint |
| JLCPCB | Comment, JLCPCB or LCSC part number, Footprint |
| PCBWay | Description, manufacturer part number, Package |
| DigiKey | Manufacturer part number |

- **Value or part number** uses the value, or takes it from the description, such as `10µF` from `10uF 10V X5R MLCC`.
- **Rating or description** gives `10V X5R` for capacitors and `1/10W` for resistors. Other parts get the start of the description, or a part number.
- **Package** shortens footprints, such as `C_0603_1608Metric` to `0603`.
- You can also pick any column as it is. A file without headings works too, with columns by number.
- Parts that are not fitted, through-hole parts, test points and mounting holes start unticked.

The file must be CSV, with commas, semicolons or tabs. Save Excel files as CSV first. There are sample BOMs in [examples](examples).

## Label lists

**Save labels...** and **Open labels...** keep your finished labels in a CSV file, which you can also write yourself:

```csv
line1,line2,line3,size,bold,font,length,copies
100nF,50V X7R,0603
Fragile,"Glass, handle with care",,90,no,Georgia,0,2
```

| Column | Meaning | If left out |
|---|---|---|
| `line1`, `line2`, `line3` | The text. At least one is needed. | empty |
| `size` | Text size in %, 20 to 110. 100 fills the printable height. | 100 |
| `bold` | `yes` or `no` | yes |
| `font` | Name of an installed font | Segoe UI |
| `length` | Label length in mm, 0 to 500. 0 fits the text. | 0 |
| `copies` | 1 to 99 | 1 |

Columns can be in any order when the first row has these names. Commas, semicolons and tabs all work as separators.
The labels in the photo come from [components.csv](examples/components.csv).

## Before you print

This is an unofficial project, not connected to Phomemo. It has been tested on one P3100D (firmware 1.0.0) with 12 mm continuous tape.
Other models, such as the P12, need different commands, and the app only lists printers named `P3100...`.
It asks before printing on any model other than the P3100D.

**Wrong commands can make the printer feed tape until you remove the batteries.** That happened once during development.
The app checks its data before sending and only uses commands recorded from the phone app, but stay near the printer the first time.
If tape keeps coming out, switch the printer off or take out the batteries.

## How it talks to the printer

The protocol was worked out from a Bluetooth recording of the Phomemo phone app. It uses Bluetooth Classic, RFCOMM channel 1.

| Bytes (hex) | Meaning |
|---|---|
| `1B 40` | Start |
| `1F 11 02 0D` | Darkness (assumed) |
| `1F 11 37 64` | Heat (assumed) |
| `1F 11 0B` | Continuous tape |
| `1F 11 35 00` | Image is not compressed |
| `1D 76 30 00 08 00 nL nH` | Image: 8 bytes (64 dots) per row, `nL nH` = number of rows |
| image data | One row per dot of label length, highest bit first, 1 = black |
| `1B 64 02` four times | Feed to the cutter |

The printer answers `1A 0F 0C` when it has finished. The resolution is about 180 dpi, measured on printed labels.

The meanings come from the recording and from the work others have done on related Phomemo printers:
[phomemo_p12](https://github.com/soburi/phomemo_p12), [phomemo_p12_app](https://github.com/alarmatwork/phomemo_p12_app) and [phomymo](https://github.com/transcriptionstream/phomymo).

## Build

Run `build.cmd`. It uses the C# compiler included with 64-bit Windows, so there is nothing to install.
`build.cmd 1.2.3` also puts a version number into the program.

Run `test.cmd` for the tests. They never contact a printer. They check, among other things, that the print data equals two recorded prints byte for byte.
`test.cmd screenshots` also updates the pictures in this file.

The web version is in [web](web): plain HTML and JavaScript, with nothing to build. `test-web.cmd` tests it, and needs Node.js 22 or newer and Chrome or Edge.
To try it on your PC, run `python -m http.server --directory web` and open `http://localhost:8000`.

Run `format-code.cmd` to format the code, or `format-code.cmd check` to only check it. This needs clang-format 23.1.5: `pip install clang-format==23.1.5`.

GitHub checks the formatting, builds and runs the tests on every push and pull request. Pull requests from others start after approval.

When a release is published with a tag such as `v1.2.3`, the same workflow gives the program that version number and attaches `LabelPrinter.exe` to the release. The file appears a minute or two after publishing. The web version is published when `main` changes.

## Licence

[MIT](LICENSE)
