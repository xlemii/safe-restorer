<p align="center">
  <img src="docs/icon.png" width="96" alt="Ikona Safe Restorer">
</p>

<h1 align="center">Safe Restorer</h1>

<p align="center">
  Zapisz ważne foldery na pendrive przed formatem Windowsa,<br>
  a potem odłóż każdy z nich na miejsce, nawet jeśli zmieniła się nazwa użytkownika albo położenie Pulpitu.
</p>

<p align="center">
  <a href="README.md">🇬🇧 English</a> ·
  <a href="https://github.com/xlemii/safe-restorer/releases">Pobierz</a> ·
  <a href="#jak-to-działa">Jak to działa</a>
</p>

---

## Po co

Przed formatem zwykle kopiujesz ręcznie kilka folderów: projekty z Pulpitu, zdjęcia, zapisy gier,
programy portable. Po instalacji trzeba pamiętać, gdzie co było. Safe Restorer pamięta to za Ciebie.

## Funkcje

- **Dwie fazy w jednym programie.** *Zapisz* przed formatem, *Wczytaj* po nim. Jeden przenośny
  `SafeRestorer.exe`, bez instalacji i bez doinstalowywania .NET.
- **Inteligentne ścieżki.** Foldery z folderów systemowych (Pulpit, Dokumenty, Obrazy, Pobrane, Muzyka,
  Wideo, AppData, folder użytkownika, Program Files) wracają do **nowego** położenia tego folderu, także
  przy innej nazwie użytkownika albo Pulpicie w OneDrive.
- **Ta sama ścieżka, podobna albo Twój wybór.** `D:\Gry` wraca do `D:\Gry`, jeśli dysk D: istnieje. Jeśli
  go nie ma, program proponuje podobne miejsce (np. `E:\Gry`) i prosi o potwierdzenie. Gdy nic nie pasuje,
  sam wskazujesz folder.
- **Wiele folderów, wiele kopii.** Zapiszesz dowolnie dużo folderów. Każda kopia ma na pendrive własny
  folder z datą, a przy wczytywaniu wybierasz, której użyć.
- **Podgląd przed kopiowaniem.** Rozwiń folder, żeby zobaczyć nazwy, formaty i rozmiary plików (z podsumowaniem
  w stylu `JPG 120 · PNG 30`), oraz przejrzyj listę programów z wyszukiwarką. Podgląd jest drzewem folderów: dwuklik otwiera plik,
  a odznaczenie pliku albo całego podfolderu pomija go w kopii. Obrazki mają miniaturkę, a po najechaniu
  większy podgląd z wymiarami.
- **Jak w ostatniej kopii.** Jedno kliknięcie zaznacza foldery z poprzedniej kopii. Zaraz po formacie odczytuje
  je z kopii na pendrive i przelicza na nowe ścieżki.
- **Zwykłe pliki.** Kopie to zwykłe foldery na pendrive, czytelne bez programu. Obok leży `manifest.json`
  z informacją, skąd pochodzi każdy folder.
- **Lista wszystkich programów do Notatnika.** Zapisuje `installed-programs.txt` ze wszystkimi programami
  z listy „Aplikacje zainstalowane” (nazwa, wersja, wydawca, strona), podzielonymi na „do pobrania ręcznie” i
  „zainstaluje winget”. Lista jest tylko odczytywana: nic nie jest odinstalowywane ani usuwane.
- **Lista programów.** Opcjonalnie zapisuje `winget export` zainstalowanych programów i po formacie pozwala
  zainstalować wybrane (każdą licencję widzisz i akceptujesz sam).
- **Bezpiecznie od początku.** Nic nie jest nadpisywane po cichu. Identyczne pliki są pomijane, a różne
  zapisywane obok z dopiskiem `(restored)`, chyba że wybierzesz inaczej.
- **Sprawdzanie przed kopiowaniem.** Wolne miejsce, limit 4 GB na plik w FAT32, nakładające się foldery,
  dysk systemowy jako cel, długie ścieżki, nieczytelne pliki oraz dowiązania (pomijane i wypisane w raporcie).
- Pasek postępu, prędkość i przycisk Anuluj. Interfejs po angielsku. Motyw jasny, ciemny i systemowy.

## Jak to działa

```
Przed formatem                              Po formacie
──────────────                              ───────────
C:\Users\Jan\Desktop\Projekty  ──┐      ┌──▶ C:\Users\Janek\OneDrive\Pulpit\Projekty   (Znaleziono)
D:\Gry\Portable                ──┼─USB──┼──▶ D:\Gry\Portable                           (Ta sama ścieżka)
                                 │      └──▶ E:\Gry\Portable   gdy nie ma D:            (Podobna, potwierdź)
                                 │
                                 └─ E:\SafeRestorer\backups\2026-11-28_2330_Mój PC\
                                        manifest.json        ← skąd pochodzi każdy folder
                                        winget-apps.json     ← programy dla winget (opcjonalnie)
                                        installed-programs.txt ← wszystkie programy, do Notatnika
                                        data\001_Projekty\…  ← zwykłe kopie plików
                                        data\002_Portable\…
```

1. **Zapisz:** wybierz foldery (albo kliknij Pulpit, Dokumenty…), wybierz pendrive i kliknij *Zapisz kopię*.
   Safe Restorer może też skopiować sam siebie na pendrive.
2. Sformatuj i zainstaluj Windows.
3. **Wczytaj:** uruchom `SafeRestorer.exe` z pendrive'a. Program znajdzie kopię i pokaże, gdzie trafi każdy
   folder (zielony = znaleziono, żółty = podobna ścieżka, czerwony = wybierz). Po potwierdzeniu skopiuje
   wszystko z powrotem.

> **O programach:** skopiowanie `Program Files` rzadko sprawia, że zainstalowany program znów działa, bo
> brakuje wpisów w rejestrze i usług. Do tego służy lista programów (winget). Kopiuj tylko programy
> portable albo foldery z danymi.

## Pobieranie

Pobierz `SafeRestorer.exe` z zakładki [Releases](https://github.com/xlemii/safe-restorer/releases). Działa na
Windows 10 i 11 (x64) i nie wymaga instalacji.

Windows SmartScreen może ostrzec o nieznanym wydawcy, bo plik nie jest podpisany certyfikatem. Możesz
przejrzeć kod i zbudować program samodzielnie (niżej).

## Budowanie ze źródeł

Wymagania: [.NET 10 SDK](https://dotnet.microsoft.com/download) na Windowsie.

```powershell
dotnet test                                   # testy
dotnet run --project src/SafeRestorer.App     # uruchomienie
dotnet publish src/SafeRestorer.App -p:PublishProfile=win-x64   # jeden plik exe w ./publish
```

## Prywatność

Safe Restorer działa offline i niczego nigdzie nie wysyła. Zapisuje tylko kopię na wybranym dysku oraz
mały plik ustawień (język i motyw) w `%LocalAppData%\SafeRestorer`.

## Licencja

[MIT](LICENSE)
