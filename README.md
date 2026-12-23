<p align="center">
  <img src="ESeriesRepair/Assets/icon_256.png" width="112" alt="ESeries Repair icon">
</p>

<h1 align="center">ESeries Repair</h1>

<p align="center">
  <b>The repair instructions, tightening torques, technical data and special tools of the BMW E-series, in a modern Windows 11 app.</b>
</p>

<p align="center">
  Made by <a href="https://bimmerdock.com"><b>BimmerDock</b></a> · <a href="https://bimmerdock.com">bimmerdock.com</a>
</p>

<p align="center">
  🇭🇺 <a href="README.hu.md">Magyar leírás</a>
</p>

<p align="center">
  <a href="https://github.com/BimmerDock/ESeriesRepair/releases/latest/download/ESeriesRepair.exe"><b>⬇️ Download ESeriesRepair.exe</b></a> · <a href="https://github.com/BimmerDock/ESeriesRepair/releases">all releases</a>
</p>

---

## Why

The old BMW TIS no longer runs well on a modern PC, and ISTA is large and slow when all you need is one torque beside the car.
**ESeries Repair** reads the E-series part of your ISTA once, and from then on shows it quickly, without ISTA.

> **The app contains no BMW data and downloads none.** You need your own ISTA.

## Features

- **All cars on one screen, or by the chassis number**: all 17 characters or the last seven. Engine, month of production and steering side
  are set from it. The number is not saved.
- **Only what is for your car**: what is certainly for another one is left out, and the page says so. One click brings it back.
- **Main group → subgroup → job**, as in the workshop manual.
- **By symptom**, with the old TIS: noises, vibrations, leakage, poor starting, or a part that does not work. The tree leads to the matching
  information and jobs, in the newer edition of ISTA where there is one.
- **One search box**: number of a job (34 11 220 or 3411220), old or new number of a tool, chassis number, or words.
- **Search in Hungarian**: with the Hungarian interface, the search understands about 600 workshop words, also without accents.
- **Tick off the steps** of a job or an inspection sheet; the app remembers how far you are. It can be turned off, and a print always has the empty
  boxes of BMW.
- **Your own cars**: give your car a name, and a licence plate if you like. Its ticks, notes and worksheet are kept apart from others of the same type.
- **Worksheet**: collect several jobs and see all their tools, torques and data together, each once. It is printed with plate, mileage and remarks, and
  with the jobs themselves if you want.
- **Tools that you have**: mark your special tools, and every job and the worksheet show which ones are missing.
- **Bookmarks and notes of your own** on any page. They are not in the library, so a new import leaves them alone, and they can be taken to
  another PC.
- **Values beside the job**: click a torque, a value or a tool in the text and it opens on the right, with the row that is meant
  marked. The job stays open.
- **It does not choose for you**: if BMW does not clearly say which value is for your car, the app shows all that are possible and
  asks you to check.
- **Printing**: the job in one piece, with its pictures, tools, torques and data, always dark on white. With a preview, where you choose
  the printer and the pages.
- **On the laptop too**: the whole library is exported into one file and imported on a PC without ISTA. Every text and picture is checked
  on the way.
- **You see whether everything is there**: for ISTA, the TIS and the books, the settings show whether they are complete, and what is missing.
- **What only the older sources have**: if you still have the old TIS (12/2007) or the PDF collection "BMW Technical Documentation"
  (1996–2000), the app adds what ISTA lacks, such as inspection sheets, the repair manual of the E31 and the test plans of the MS42.
  These pages are marked as old.
- **English and Hungarian** interface, light and dark theme, built-in help (F1).

The BMW documents themselves are in English.

## Requirements

- Windows 10 or 11, 64-bit.
- Your own BMW ISTA with English texts. 4.59.40 was tried. It is only needed once.
- Optional: the old TIS (12/2007) and the PDF collection. Reading the PDF files needs text recognition, which comes with the English
  (or another Latin) language of Windows.
- About 2.7 GB for the library, and the same again while something is added to it.

## Use

1. Start the app, click **Import from ISTA** and choose the folder of ISTA or the drive it is on. This takes a few minutes. ISTA is
   only read: it is not started and nothing in it is changed.
2. If you have them, add the others too: *Settings → Add the old TIS* (less than a minute) and *Add old PDF books* (a minute or two).
   The app only reads them, and only takes what is missing.
3. Choose your car, then a job.

The library is one file: `C:\ProgramData\BimmerDock\Repair\repair.replib`. To take it to another PC: *Settings →
Export library* (to a USB stick, for example), and *Import library* on the other PC.

| Key | |
|---|---|
| Ctrl+K | search |
| Ctrl+P | print the job with its values, or the worksheet |
| Alt+Left | back |
| Esc | close the picture, the panel on the right, the search |
| F1 | help |

The app does not go online. Settings, your notes, logs and films that were played are in `%LOCALAPPDATA%\ESeriesRepair`.

## The other BimmerDock apps

- [ESeries Wiring](https://github.com/BimmerDock/ESeriesWiring): wiring diagrams, pin assignments and component locations from your own WDS.
- [ESeries Link](https://github.com/BimmerDock/ESeriesLink): finds, checks, reserves and releases ICOM interfaces for the E-series tools.
- [E-Series ⇄ ISTA+ Switch](https://github.com/BimmerDock/ESeriesSwitch): one click between the old E-series tools and ISTA+.

## Development

```
ESeriesRepair.Core    import from ISTA, the old TIS and the PDF books, library, search, reading of the pages (net10.0)
ESeriesRepair         WPF app (.NET 10, Fluent theme)
ESeriesRepair.Tests   xUnit tests
```

```powershell
dotnet test ESeriesRepair.slnx
dotnet run --project ESeriesRepair
```

> Never commit BMW data (text, picture, library file) or real chassis numbers. The tests work with a tiny made-up ISTA, TIS and book.

## License

[MIT](LICENSE) © 2026 [BimmerDock](https://bimmerdock.com). The license is for the app, not for the content of ISTA, the TIS and the books.

Not affiliated with BMW AG, nor supported or approved by it. BMW and ISTA are names of their owner. Use it at your own risk:
brakes, steering and airbags are matters of life, so check the values, and leave what you are not sure of to a specialist. The
software is provided "as is", without warranty of any kind.
