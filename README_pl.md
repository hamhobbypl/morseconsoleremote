# MorseCONSOLE Remote 0.4: instalacja na Raspberry Pi

[English](README_en.md)

Instrukcja prowadzi od pustej karty pamięci do działającej stacji. Polecenia możesz kopiować w całości. Podmień tylko te słowa:

| W poleceniu | Wpisz |
| --- | --- |
| `UZYTKOWNIK` | nazwę konta ustawioną w Raspberry Pi Imager |
| `ADRES_IP` | adres Raspberry Pi w Twojej sieci, np. z listy urządzeń w routerze |

## Czego potrzebujesz

* Raspberry Pi z kartą pamięci, dobrym zasilaczem i dostępem do Internetu.
* Radia z tabeli na końcu i kabla USB do sterowania CAT.
* Dźwięku z radia: przez USB radia, kartę dźwiękową USB albo przetwornik PCM1808.
* Komputera z systemem Windows, macOS lub Linux w tej samej sieci.
* Pliku `MorseCONSOLE-Remote-0.4-armhf.tar.gz`.
* Klienta MorseCONSOLE REMOTE na urządzeniu, z którego będziesz obsługiwać stację.

| Raspberry Pi | Stan |
| --- | --- |
| 3 B+ | sprawdzone |
| Pierwsze Raspberry Pi 1, Zero i Zero W (ARMv6) | nie działa |
| Pozostałe z procesorem ARMv7 lub nowszym | niesprawdzone |
| 5 z przetwornikiem PCM1808 | nie działa, użyj dźwięku przez USB |

## Bezpieczeństwo

* **Kto zna kod parowania, może sterować radiem, także włączyć nadawanie.** Terminal CAT oraz włączanie i wyłączanie radia z klienta są domyślnie dozwolone. Zmienisz to w kroku 7.
* Połączenie nie jest szyfrowane. Używaj go tylko w zaufanej sieci lokalnej lub przez VPN. Nie przekierowuj portów z Internetu.
* Klucz GPIO po uruchomieniu może włączyć nadajnik. Po instalacji jest wyłączony i tak go zostaw do kroku 9.
* Pierwsze próby zrób na sztucznym obciążeniu.

## 1. Przygotuj kartę pamięci

W [Raspberry Pi Imager](https://www.raspberrypi.com/software/) wybierz swój model i system **Raspberry Pi OS Lite (32-bit)** w wersji **Trixie**. Zwykle jest w grupie „Raspberry Pi OS (other)”. Wersje 64-bit i Legacy (Bookworm) nie zadziałają.

W ustawieniach systemu podaj nazwę użytkownika i hasło, włącz SSH oraz wpisz dane Wi-Fi, jeśli nie używasz kabla. Zapisz kartę, włóż ją do Raspberry Pi i włącz zasilanie.

Znajdź adres Raspberry Pi w routerze i zarezerwuj go (DHCP), żeby się nie zmieniał.

Instalator jest przeznaczony tylko dla czystego systemu. Nie aktualizuje wcześniejszej instalacji MorseCONSOLE Remote.

## 2. Skopiuj archiwum i zaloguj się

Na komputerze otwórz terminal (w Windows: PowerShell) i przejdź do katalogu z pobranym archiwum. Jeśli jest w katalogu Downloads (Pobrane):

```sh
cd ~/Downloads
```

Dalsze polecenia są takie same w Windows, macOS i Linuksie:

```sh
scp MorseCONSOLE-Remote-0.4-armhf.tar.gz UZYTKOWNIK@ADRES_IP:
```

```sh
ssh UZYTKOWNIK@ADRES_IP
```

Przy pierwszym połączeniu potwierdź klucz, wpisując `yes`. Podczas wpisywania hasła na ekranie nic się nie pojawia. **Od tego miejsca wszystkie polecenia wykonuj w tym oknie, na Raspberry Pi.**

## 3. Rozpakuj i sprawdź

```sh
tar -xzf MorseCONSOLE-Remote-0.4-armhf.tar.gz
cd MorseCONSOLE-Remote-0.4
```

Jeśli masz plik `RASPBERRYPI_Installer-0.4.zip`, zamiast `tar` wykonaj `sudo apt-get update`, `sudo apt-get install -y unzip` i `unzip RASPBERRYPI_Installer-0.4.zip`. Zawartość jest ta sama.

```sh
sha256sum -c SHA256SUMS
```

Przy każdym pliku ma być `OK` (w polskim systemie `DOBRZE`). Jeśli choć jeden się nie zgadza, skopiuj archiwum ponownie.

```sh
dpkg --print-architecture
grep VERSION_CODENAME /etc/os-release
```

Wynik ma zawierać `armhf` i `trixie`. Inny oznacza zły system na karcie. Wróć do kroku 1.

## 4. Zainstaluj

Wykonaj **jedno** z dwóch poleceń.

Yaesu FT-710 z przystawką widma FT4222:

```sh
sudo sh install.sh --ft4222
```

Każda inna stacja:

```sh
sudo sh install.sh
```

Instalator pobiera potrzebne pakiety z Internetu. Na końcu powinien wypisać:

```text
Installed. Services remain stopped. Next: sudo morseconsole-config
```

## 5. Sprawdź program bez radia

W tym samym katalogu, bez `sudo`:

```sh
python3 test-local.py
```

Powinno pojawić się pięć wierszy zaczynających się od `OK`: `CAT 2 default`, `neural 2.2`, `standard 1.0`, `hybrid 1.0` i `audio FFT`. Komunikaty o braku CAT są tu normalne.

## 6. Skonfiguruj stację

Podłącz radio do Raspberry Pi, włącz je i zostaw na odbiorze. Uruchom:

```sh
sudo morseconsole-config
```

Menu jest po angielsku. Poruszasz się strzałkami i klawiszem Tab, wybierasz klawiszem Enter. Zmiany zapisują się od razu.

Jeśli używasz PCM1808, najpierw przejdź do części [Przetwornik PCM1808](#przetwornik-pcm1808). W pozostałych przypadkach wybierz **Wizard**. Przycisk Back pomija krok.

1. **Radio model**: producent i model.
2. **CAT port**: port radia, najlepiej nazwa z numerem seryjnym. Jeśli radio Yaesu pokazuje dwa porty CP2105, wybierz ten z `if00`. **Port z `if01` służy do PTT i kluczowania, a jego otwarcie może włączyć nadawanie.**
3. **Detect radio**: program pyta radio o model i sprawdza prędkość. Niczego nie nadaje.
4. **RF spectrum**: przystawka widma albo `No adapter`. W części radii Icom widmo daje samo radio. Przy pozostałych program poinformuje, że pokaże widmo z dźwięku.
5. **Sound card**: karta z dźwiękiem radia. Karta wbudowana w radio często nazywa się `CODEC`.
6. **Wi-Fi**: `Leave as it is`, jeśli sieć już działa.
7. **Server address**: adres Raspberry Pi w sieci. Z adresem `127.0.0.1` klient się nie połączy.
8. **Pairing code**: `Generate a new code`. Zapisz kod, będzie potrzebny w kliencie.
9. **RBN**: Twój znak, jeśli chcesz korzystać z Reverse Beacon Network. Puste pole wyłącza RBN.
10. **Services**: klawiszem spacji zaznacz **Server and CW decoder** i **Radio driver**. **GPIO keyer** zostaw niezaznaczony. Wybierz Apply.

Program potwierdzi start komunikatem `Services are running`.

## 7. Sprawdź dźwięk i uprawnienia

W tym samym programie:

* **Audio → Test: record 3 seconds and measure the level** mierzy poziom. Powinno pojawić się `The card delivers audio`. Poziom karty USB zmienisz w **Input level**, a przy zbyt silnym sygnale obniż go też w radiu.
* **Network and access → CAT terminal** wyłącza przesyłanie dowolnych komend do radia.
* **Network and access → Radio power** zabrania włączania i wyłączania radia z klienta. Nie ogranicza terminala CAT.
* **GPIO keyer → BK-IN check**: jeśli nie będziesz używać klucza GPIO, odpowiedz, że stacja go nie używa.
* **Check settings** wypisuje problemy w ustawieniach.

Wybierz **Finish**. Jeśli program zapyta o restart usług, zgódź się.

## 8. Zrestartuj i połącz się

```sh
sudo reboot
```

Po około minucie zaloguj się ponownie przez `ssh` i sprawdź usługi:

```sh
systemctl is-active raspremote-trx raspremote
```

Mają być dwa wiersze `active`. Następnie:

```sh
sudo morseconsole-config --check
```

Oczekiwany wynik to `No problems found in the settings.` Wiersze `Note` to uwagi, a `ERROR` trzeba poprawić.

W kliencie REMOTE wpisz adres Raspberry Pi, port TCP `53711` i kod parowania. Ustaw w radiu CW i sprawdź częstotliwość, dźwięk, widmo i dekodowany tekst.

## 9. Opcjonalnie: klucz GPIO

Klucz pozwala nadawać CW z klienta przez wyjście GPIO Raspberry Pi. Domyślnie to **GPIO17, czyli pin 11 złącza**. Stan wysoki oznacza nadawanie. Nie łącz GPIO bezpośrednio z gniazdem klucza w radiu, użyj układu pośredniczącego, np. z transoptorem.

1. Odłącz nadajnik od układu.
2. W `sudo morseconsole-config` otwórz **GPIO keyer** i sprawdź numer GPIO. W **Output** możesz na próbę wybrać `Dry run, no keying`. Klucz przyjmuje wtedy znaki, ale nie steruje wyjściem.
3. W **Services → Choose which services should run** zaznacz także **GPIO keyer** i potwierdź ostrzeżenie. Pozostałe dwie usługi zostaw zaznaczone.
4. Sprawdź układ i polaryzację. W spoczynku wyjście ma być w stanie niskim.
5. Jeśli była włączona próba, wybierz w **Output** `Keying through GPIO`, a przy wyjściu z programu zgódź się na restart usługi.
6. Dopiero teraz podłącz radio, najpierw ze sztucznym obciążeniem.

W kliencie port klucza to UDP `7373`.

## Przetwornik PCM1808

PCM1808 zastępuje kartę dźwiękową USB. Nie działa na Raspberry Pi 5.

1. W `sudo morseconsole-config` wybierz **Audio → PCM1808 converter → Converter**. Jeśli moduł nie ma własnego generatora, wybierz zegar z GPIO4. Zgódź się na użycie PCM1808 jako źródła dźwięku.
2. Wyjdź z programu, nie zgadzaj się na restart i wyłącz Raspberry Pi poleceniem `sudo poweroff`. Odłącz zasilanie.
3. Podłącz moduł:

| Moduł | Pin złącza | Sygnał |
| --- | --- | --- |
| 5V | 2 | 5 V |
| 3.3V | 1 | 3,3 V |
| GND | 6 | masa |
| BCK | 12 | GPIO18 |
| LRC (LRCK) | 35 | GPIO19 |
| OUT (DOUT) | 38 | GPIO20 |
| SCK (SCKI) | 7 | GPIO4, nie podłączaj, jeśli moduł ma własny generator |
| MD0 i MD1 | 17 | 3,3 V |
| FMT | 39 | masa |

4. Dźwięk z radia podłącz do LIN i masy, najwyżej 3 V międzyszczytowo. Nie używaj bezpośrednio wyjścia głośnikowego. Nigdy nie podawaj 5 V na GPIO.
5. Włącz zasilanie, zaloguj się i wróć do kroku 6. W **Sound card** zostaw `pcm1808`. W teście dźwięku szczyt powinien mieć od -20 do -6 dB. Wzmocnienie ustawisz w **PCM1808 converter → Gain**.

## Wi-Fi w terenie

Menu **Wi-Fi → Access point** tworzy własną sieć Raspberry Pi, domyślnie z adresem `10.42.0.1`. Wbudowana karta nie może jednocześnie tworzyć sieci i być połączona z inną.

Każdą zmianę potwierdź przyciskiem **Keep**. Bez tego poprzednie ustawienia wrócą po 5 minutach. Jeśli zmiana przerwie SSH, połącz się z nową siecią i w ciągu 5 minut uruchom ponownie `sudo morseconsole-config`. Nowy adres serwera wpisz też w kliencie.

## Gdy coś nie działa

| Objaw | Co zrobić |
| --- | --- |
| `Requires Raspberry Pi OS 32-bit Trixie` | Na karcie jest inny system. Wróć do kroku 1. |
| `ARMv7 or newer required` | Ten model Raspberry Pi nie jest obsługiwany. |
| `Fresh install only` lub `Existing raspremote account or group` | MorseCONSOLE Remote już tu jest albo poprzednia instalacja została przerwana. Przygotuj kartę od nowa. Ustawienia z `/etc/raspremote` najpierw skopiuj. |
| Błąd pobierania podczas instalacji | Sprawdź Internet i uruchom to samo polecenie jeszcze raz. |
| Radio nie odpowiada | Sprawdź, czy jest włączone, czy wybrany jest właściwy port CAT i czy prędkość w menu radia jest taka sama. |
| `Almost silence` w teście dźwięku | Sprawdź wybraną kartę, poziom w radiu i **Input level**. |
| Klient się nie łączy | Sprawdź adres, port i kod. **Server address** nie może być `127.0.0.1`. Oba urządzenia muszą być w tej samej sieci lub VPN. |
| Zacięcia lub zrywanie dźwięku | Wykonaj `vcgencmd get_throttled`. Wynik inny niż `throttled=0x0` zwykle oznacza słaby zasilacz lub kabel albo przegrzanie. |

Dziennik usług:

```sh
sudo journalctl -u raspremote-trx -u raspremote -u raspremote-keyer -n 60 --no-pager
```

Zgłaszając problem, dołącz ten wynik, model Raspberry Pi i model radia. Nie podawaj kodu parowania. Dziennik może zniknąć po restarcie, więc zapisz go wcześniej.

## Obsługiwane radia

| Producent | Modele | Widmo RF |
| --- | --- | --- |
| Yaesu | FT-710 | z przystawki FT4222 |
| Yaesu | FTDX10 | z przystawki RP2040 https://github.com/rysiekuk/FTDX10_RP2040_SPI_USB |
| Yaesu | FT-891, FT-991, FT-991A, FTDX101D, FTDX101MP | brak, widmo z dźwięku |
| Icom | IC-705, IC-7300, IC-7300MK2, IC-7610, IC-7760, IC-9700 | z radia przez USB - nie testowane |
| Icom | IC-7100, IC-7600, IC-9100 | brak, widmo z dźwięku |
| Kenwood | TS-480SAT, TS-480HX, TS-590S, TS-590SG, TS-890S | brak, widmo z dźwięku |
| Elecraft | K3/K3S, K4, KX2, KX3 | brak, widmo z dźwięku |
| QRP Labs | QMX | brak, widmo z dźwięku |
| Xiegu | G90, X6100/X6200 | brak, widmo z dźwięku |

Obsługa radii innych niż FT-710 i FTDX10 powstała z dokumentacji CAT i została sprawdzona tylko z symulatorami.

Widmo z radia Icom wymaga w jego menu CI-V ustawień **CI-V USB Port: Unlink from [REMOTE]** i **CI-V USB Baud Rate: 115200**.

Ręczną edycję plików i pozostałe szczegóły opisuje `README.md` w katalogu `MorseCONSOLE-Remote-0.4`.
