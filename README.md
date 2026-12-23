# P3100D label maker

A small Windows app for printing labels on the **Phomemo P3100D** Bluetooth label maker with 12 mm continuous tape.
It prints many different labels as one strip, so you only lose the blank tape at the ends once.

![Component labels with cutting lines](docs/screenshot-components.png)

- Up to three lines per label, with font, size, bold, fixed length and copies
- Import and save label lists as CSV
- Preview of the whole strip, with its length
- One small `.exe`: no installation, no driver, and no pairing in Windows

![Labels with different fonts and sizes](docs/screenshot-styles.png)

## Download

Get `LabelPrinter.exe` from the [latest release](https://github.com/Johboh/p3100d-label-maker/releases/latest) and put it in a folder of its own.
It saves `printer.txt` (the printer's Bluetooth address) and `settings.txt` next to itself.

The program is not signed, so Windows may warn you the first time you start it.

## Use

1. Switch the printer on, and close the Phomemo phone app if it is connected.
2. Type your labels in the list, or click **Import CSV...**.
3. Set the space between labels. For small labels, 2 mm with **Cutting lines** works well.
4. Check the preview and the length, then click **Print**.

The first print takes about 10 seconds longer, while the app searches for the printer.

Each print also uses about 5 cm of blank tape: roughly 2.5 cm before the first label and 2.5 cm after the last one.

## CSV format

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
There are examples in [examples](examples).

## Before you print

This is an unofficial project, not connected to Phomemo. It has been tested on one P3100D (firmware 1.0.0) with 12 mm continuous tape.
Other models, such as the P12, need different commands, and the app only looks for printers named `P3100...`.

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

Run `test.cmd` for the tests. They never contact a printer. They check, among other things, that the print data equals two recorded prints byte for byte.
`test.cmd screenshots` also updates the pictures in this file.

GitHub builds and tests every pull request and every change to `main`. When a release is published, the same workflow attaches `LabelPrinter.exe` to it.

## Licence

[MIT](LICENSE)
