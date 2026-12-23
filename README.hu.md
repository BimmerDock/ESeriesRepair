<p align="center">
  <img src="ESeriesRepair/Assets/icon_256.png" width="112" alt="ESeries Repair ikon">
</p>

<h1 align="center">ESeries Repair</h1>

<p align="center">
  <b>A BMW E-szériák javítási utasításai, nyomatékai, műszaki adatai és célszerszámai, modern Windows 11-es appban.</b>
</p>

<p align="center">
  Készítette: <a href="https://bimmerdock.com"><b>BimmerDock</b></a> · <a href="https://bimmerdock.com">bimmerdock.com</a>
</p>

<p align="center">
  🇬🇧 <a href="README.md">English README</a>
</p>

<p align="center">
  <a href="https://github.com/BimmerDock/ESeriesRepair/releases/latest/download/ESeriesRepair.exe"><b>⬇️ ESeriesRepair.exe letöltése</b></a> · <a href="https://github.com/BimmerDock/ESeriesRepair/releases">összes kiadás</a>
</p>

---

## Miért

A régi BMW TIS mai gépen már nehezen fut, az ISTA pedig nagy és lassú, ha csak egy nyomaték kell az autó mellett. Az
**ESeries Repair** egyszer beolvassa az ISTA-d E-szériás részét, és onnantól ISTA nélkül, gyorsan mutatja.

> **Az app nem tartalmaz BMW-adatot, és nem is tölt le ilyet.** Saját ISTA kell hozzá.

## Funkciók

- **Minden autó egy képernyőn, vagy alvázszámmal**: mind a 17 karakterrel vagy az utolsó héttel. Ettől a motor, a gyártási hónap és a
  kormányoldal is beáll. Az alvázszámot az app nem menti.
- **Csak ami az autódhoz való**: ami biztosan másikhoz tartozik, kimarad, és ezt a lap ki is írja. Egy kattintással visszahozható.
- **Főcsoport → alcsoport → munka**, mint a javítási kézikönyvben.
- **Tünet szerint**, a régi TIS-szel: zaj, rezgés, szivárgás, rossz indulás, vagy egy alkatrész, ami nem működik. A fa a hozzá illő
  tudnivalókhoz és munkákhoz vezet, ahol van, ott az ISTA újabb változatához.
- **Egyetlen kereső**: munkaszám (34 11 220 vagy 3411220), a szerszám régi vagy új száma, alvázszám vagy szavak.
- **Magyar keresés**: a kereső kb. 600 műhelyszót ért, ékezet nélkül is (féktárcsa, vízpumpa, olajfolyás), és angolul keresi meg a lapot.
- **Kipipálható lépések** a munkáknál és az átvizsgálási lapokon; az app megjegyzi, hol tartasz. Kikapcsolható, és nyomtatva mindig az eredeti, üres
  négyzetek látszanak.
- **Saját autók**: adj nevet az autódnak, és ha akarod, rendszámot. A pipái, jegyzetei és munkalapja külön vannak a többi ugyanilyen típustól.
- **Munkalap**: gyűjts össze több munkát, és egyben látod az összes szerszámot, nyomatékot és adatot, mindegyiket egyszer. Rendszámmal, km-állással és
  megjegyzéssel nyomtatható, a munkákkal együtt is.
- **Megvan a szerszám**: jelöld be, melyik célszerszám van meg; a munkánál és a munkalapon látod, mi hiányzik.
- **Saját könyvjelző és jegyzet** bármelyik laphoz. Nem a könyvtárban vannak, így az új beolvasás nem bántja őket, és másik gépre is átvihetők.
- **Értékek a munka mellett**: kattints a szövegben egy nyomatékra, értékre vagy szerszámra, és jobb oldalt nyílik meg, a keresett
  sor kiemelésével. A munka nyitva marad.
- **Nem választ helyetted**: ha a BMW nem írja le egyértelműen, melyik érték való az autódhoz, az app mindet megmutatja, ami szóba
  jöhet, és szól, hogy nézd meg.
- **Nyomtatás**: a munka egyben, a képeivel, szerszámaival, nyomatékaival és adataival, mindig fehér papírra sötéttel. Előnézettel, ahol
  a nyomtatót és az oldalakat is kiválaszthatod.
- **Laptopon is**: a teljes könyvtár egyetlen fájlba exportálható, és ISTA nélküli gépen importálható. Az app közben minden szöveget és
  képet ellenőriz.
- **Látod, hogy megvan-e minden**: a beállítások az ISTA-nál, a TIS-nél és a könyveknél is kiírják, hogy teljes-e, és mi hiányzik.
- **Ami csak a régebbi forrásokban van meg**: ha megvan a régi TIS (12/2007) vagy a „BMW Technical Documentation” PDF-gyűjtemény
  (1996–2000), az app hozzáadja, ami az ISTA-ból hiányzik, például az átvizsgálási lapokat, az E31 javítási könyvét és az MS42
  vizsgálati terveit. Ezeket a lapokat réginek jelöli.
- **Magyar és angol** felület, világos és sötét téma, beépített súgó (F1).

Maguk a BMW-dokumentumok angolok.

## Követelmények

- Windows 10 vagy 11, 64 bites.
- Saját BMW ISTA angol szövegekkel. A 4.59.40 lett kipróbálva. Csak egyszer kell.
- Nem kötelező: a régi TIS (12/2007) és a PDF-gyűjtemény. A PDF-ek beolvasásához szövegfelismerés kell, ez a Windows angol (vagy más
  latin betűs) nyelvével jön.
- Kb. 2,7 GB hely a könyvtárnak, és még egyszer ennyi, amíg valami hozzáadódik.

## Használat

1. Indítsd el az appot, kattints a **Beolvasás ISTA-ból** gombra, és válaszd ki az ISTA mappáját vagy a meghajtót, amin van. Ez pár
   perc. Az app az ISTA-t csak olvassa: nem indítja el, és semmit nem módosít benne.
2. Ha megvannak, add hozzá a többit is: *Beállítások → Régi TIS hozzáadása* (nem egész perc) és *Régi PDF-könyvek hozzáadása* (egy-két
   perc). Az app ezeket is csak olvassa, és csak azt veszi át, ami hiányzik.
3. Válassz autót, aztán munkát.

A könyvtár egyetlen fájl: `C:\ProgramData\BimmerDock\Repair\repair.replib`. Másik gépre így viheted át: *Beállítások → Könyvtár
exportálása* (például pendrive-ra), a másik gépen pedig *Könyvtár importálása*.

| Billentyű | |
|---|---|
| Ctrl+K | keresés |
| Ctrl+P | a munka nyomtatása az értékekkel, vagy a munkalapé |
| Alt+Balra | vissza |
| Esc | kép, jobb oldali panel, keresés bezárása |
| F1 | súgó |

Az app nem megy fel a netre. A beállítások, a saját jegyzetek, a naplók és a lejátszott filmek helye: `%LOCALAPPDATA%\ESeriesRepair`.

## A többi BimmerDock app

- [ESeries Wiring](https://github.com/BimmerDock/ESeriesWiring): kapcsolási rajzok, lábkiosztások és beépítési helyek a saját WDS-edből.
- [ESeries Link](https://github.com/BimmerDock/ESeriesLink): ICOM interfészek keresése, ellenőrzése, foglalása és felszabadítása az E-szériás toolokhoz.
- [E-Series ⇄ ISTA+ Switch](https://github.com/BimmerDock/ESeriesSwitch): egy kattintás a régi E-szériás toolok és az ISTA+ között.

## Fejlesztés

```
ESeriesRepair.Core    beolvasás az ISTA-ból, a régi TIS-ből és a PDF-könyvekből, könyvtár, keresés, a lapok értelmezése (net10.0)
ESeriesRepair         WPF app (.NET 10, Fluent téma)
ESeriesRepair.Tests   xUnit tesztek
```

```powershell
dotnet test ESeriesRepair.slnx
dotnet run --project ESeriesRepair
```

> BMW-adatot (szöveget, képet, könyvtárfájlt) és valódi alvázszámot soha ne commitolj. A tesztek kitalált, apró ISTA-val,
> TIS-szel és könyvvel dolgoznak.

## Licenc

[MIT](LICENSE) © 2026 [BimmerDock](https://bimmerdock.com). A licenc az appra vonatkozik, az ISTA, a TIS és a könyvek tartalmára nem.

Nem kapcsolódik a BMW AG-hez, és a BMW AG nem támogatja vagy hagyja jóvá. A BMW és az ISTA név a jogtulajdonosé. Használata saját
felelősségre történik: a fék, a kormánymű és a légzsák életveszélyes, ha hibás, ezért ellenőrizd az értékeket, és amiben nem vagy
biztos, bízd szakemberre. A program „ahogy van” alapon, mindennemű garancia nélkül érhető el.
