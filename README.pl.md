[Polski](README.pl.md) · [English](README.md)

# Serwer FT-710 / FTDX10 na Raspberry Pi

Instrukcja budowy samodzielnego serwera stacji z Raspberry Pi 3 Model B+, Ethernetem i Raspberry Pi OS Lite 32-bit (Trixie, armhf). Po uruchomieniu obie usługi działają w tle bez monitora i klawiatury.

| Tor | Połączenie z radiem | Funkcja |
| --- | --- | --- |
| CAT | USB, CP2105 Enhanced | Pełne sterowanie dla `ID0761;` (FTDX10) i `ID0800;` (FT-710); `ID0840;` umożliwia tylko odczyt częstotliwości VFO |
| Widmo RF | USB, FT4222 lub USB CDC raw SPI | Sprzętowe ramki dla `0761`/`0800`; oznaczone ramki audio dla `0840`, innych nieobsługiwanych ID lub braku odpowiedzi CAT |
| Audio RX | USB Audio, ALSA | Odbiór mono 48 kHz, dekodowanie CW na Pi, strumień Opus lub PCM do odbiornika |
| Kluczowanie CW | GPIO17 przez izolowany interfejs do KEY | Osobna usługa wykonuje polecenia kluczowania. Audio RX jest jednokierunkowe |

## Zachowanie zależne od ID radia

| Odpowiedź CAT | Obsługa radia | Zachowanie audio i widma |
| --- | --- | --- |
| `ID0761;` | FTDX10; pełne sterowanie CAT | Przy `rfTransport: "auto"` wybiera mostek RP2040 USB CDC i używa sprzętowych ramek RF. Audio pozostaje niefiltrowane. |
| `ID0800;` | FT-710; pełne sterowanie CAT | Przy `rfTransport: "auto"` wybiera FT4222 i używa sprzętowych ramek RF. Audio pozostaje niefiltrowane. |
| `ID0840;` | CAT tylko do odczytu: `FA;`, `FB;` i `VS;` podają częstotliwości VFO; pozostałe sterowanie radiem jest niedostępne. | Używa zapasowego audio: `audioStart` jest filtrowany pasmowo 550–850 Hz (szerokość 300 Hz, środek 700 Hz). Pełne pasmo audio tworzy oznaczone, syntetyczne widmo 3 kHz wycentrowane na aktywnym VFO, niezależnie od trybu. |
| Inne ID lub brak odpowiedzi CAT | Odczyt VFO jest niedostępny. | To samo filtrowane audio i syntetyczne widmo, ale z osią częstotliwości audio 0–3000 Hz i bez znacznika strojenia. |

Widmo wyliczone z audio służy wyłącznie do wyświetlania i nie jest rzeczywistym pomiarem RF ani próbkami IQ. Pole `frequencyHz` oznacza środek VFO tylko wtedy, gdy CAT udostępnia jego odczyt; w przeciwnym razie ma wartość null. Jawne `rfTransport` nadpisuje automatyczny wybór sprzętu, ale nie zmienia zapasowego widma audio dla nieobsługiwanych ID.

## 1. Przygotowanie sprzętu i systemu

1. Przygotuj Pi, zasilacz, kartę microSD, Ethernet i przewód USB do transmisji danych. Przewód KEY pozostaw odłączony do zakończenia testów.
2. W Raspberry Pi Imager wybierz model Pi i Raspberry Pi OS Lite **32-bit Trixie**. Ustaw nazwę hosta np. ft710, własnego użytkownika i dostęp SSH z kluczem publicznym. Zapisz obraz na właściwej karcie.
3. Podłącz Ethernet i uruchom Pi. Sprawdź adres w routerze i zarezerwuj go w DHCP. W przykładach Pi ma adres **192.168.1.50**. Wszędzie zastąp go własnym. Zaloguj się przez `ssh operator@192.168.1.50`, zastępując operator swoim loginem.
4. Połącz gniazdo USB-B radia z Pi i włącz radio w odbiorze. Ustaw USB CAT na 38400 bit/s i zgodne bity stopu. Konfiguracja referencyjna używa dwóch. Zwolnij port CAT i wejście audio, jeżeli korzysta z nich inna usługa.
5. Sprawdź system i zainstaluj narzędzia na Pi.

```sh
cat /etc/os-release
dpkg --print-architecture
hostname -I
sudo apt update
sudo apt install git ca-certificates curl usbutils mono-devel libmono-system-web-extensions4.0-cil libmono-system-drawing4.0-cil alsa-utils libopus0 python3 python3-libgpiod
python3 -c 'import gpiod.line, gpiod; print(gpiod.request_lines)'
```

Oczekiwany wynik architektury to **armhf**. Dołączony skrypt pobiera bibliotekę ARMv7 hard-float. Na arm64 potrzebna jest inna biblioteka. Fizyczne kluczowanie wymaga API gpiod 2.x.

## 2. Porty i kierunki połączeń

| Protokół i port docelowy | Kierunek | Zastosowanie |
| --- | --- | --- |
| TCP 22 | administrator → Pi | SSH do instalacji i obsługi |
| TCP 53711 | odbiornik → Pi | JSON, stan, CAT, widmo, tekst CW, start i stop audio |
| UDP 7373 | odbiornik → Pi | Kluczowanie, PING i STOP. Również lokalne sprawdzenie zajętości przez serwer CAT |
| UDP np. 53710 | Pi → odbiornik | Audio RX. Port wybiera odbiornik w zakresie 1024–65535 przy żądaniu audioStart |
| TCP 7000 | Pi → telnet.reversebeacon.net | Opcjonalne korekty znaków CW z RBN |

Używaj zaufanego LAN lub szyfrowanego VPN. Token jest przesyłany jawnie. Ogranicz dostęp do portów stacji do uprawnionych urządzeń. Nie przekierowuj ich na publiczny Internet. W VPN zapewnij trasę powrotną dla UDP. Port audio otwierasz po stronie odbiornika. Adres odbiornika wynika z połączenia TCP. Widmo korzysta z tego samego portu TCP co CAT.

## 3. Rozpoznanie radia

```sh
lsusb
ls -l /dev/serial/by-id/
arecord -l
ls -l /dev/gpiochip0
```

- **CAT** — znajdź CP2105 Dual UART Bridge (10c4:ea70). W stacji referencyjnej Enhanced ma końcówkę `-if00-port0`. Skopiuj pełną ścieżkę własnego urządzenia. Numer ttyUSB może się zmienić po restarcie.
- **RF** — sprawdź `lsusb -d 0403:601c`. Instalator dodaje regułę udev dla tego identyfikatora FT4222.
- **Mostek RF RP2040 (opcjonalnie)** — znajdź port USB CDC w `/dev/serial/by-id/` lub `/dev/ttyACM*`. Domyślne `MODE_DIAG=0` firmware wysyła ramkowane pakiety 4096-bajtowe; `MODE_DIAG=2` wysyła te same bajty SPI bez znaczników ramek USB.
- **Audio** — w wyniku arecord odczytaj nazwę karty i numer urządzenia. Dla karty Device i urządzenia 0 użyj `plughw:CARD=Device,DEV=0`. Przed startem serwera sprawdź poziom przez pięć sekund.

```sh
arecord -D plughw:CARD=Device,DEV=0 -f S16_LE -c 1 -r 48000 -t raw -d 5 -V mono /dev/null
```

Jeżeli widać tylko CP2105, sprawdź zasilanie radia, przewód i urządzenia USB po pełnym starcie FT-710. Sam port szeregowy nie potwierdza dostępności widma i dźwięku.

## 4. Pobranie i instalacja

Skopiuj cały katalog projektu na Pi do ~/MorseCONSOLE_REMOTE albo sklonuj repozytorium poleceniem `git clone ADRES_REPOZYTORIUM ~/MorseCONSOLE_REMOTE` po podstawieniu adresu GitHub. Wszystkie dalsze polecenia wykonuj na Pi.

```sh
cd ~/MorseCONSOLE_REMOTE
sh build.sh
sh deploy/fetch-ft4222.sh
sudo sh deploy/install.sh
ldd /opt/raspremote/lib/libft4222.so
```

Kompilacja tworzy RaspRemote.exe uruchamiany przez Mono na Linuxie. Skrypt pobiera [LibFT4222 z archiwum usbio](https://github.com/strongtek/usbio/tree/main/imports/linux/libft4222-linux-1.4.4.188/build-arm-v7-hf) i weryfikuje SHA-256. Przy błędzie sumy przerwij instalację. W wyniku ldd sprawdź, czy nie ma „not found”. [Informacje producenta FTDI](https://ftdichip.com/software-examples/ft4222h-software-examples/).

Instalator tworzy konto systemowe raspremote, kopiuje program do /opt/raspremote, instaluje regułę USB, ustawia ścieżkę biblioteki i rejestruje dwie usługi. Pierwsze uruchomienie wymaga konfiguracji. Istniejące pliki w /etc/raspremote pozostają zachowane.

## 5. Token, CAT, widmo i audio

Wygeneruj własny token z ośmiu wielkich liter lub cyfr. Zachowaj go prywatnie. Nie umieszczaj konfiguracji stacji w repozytorium.

```sh
python3 -c 'import secrets,string; print("".join(secrets.choice(string.ascii_uppercase+string.digits) for _ in range(8)))'
sudoedit /etc/raspremote/remote.json
```

Przykład wymaga zastąpienia pola code wygenerowanym tokenem, adresu bind adresem Pi i pola cat rzeczywistą ścieżką. Dopasuj audio do wyniku arecord.

```json
{
  "bind": "192.168.1.50",
  "port": 53711,
  "code": "",
  "cat": "/dev/serial/by-id/usb-Silicon_Labs_CP2105_Dual_USB_to_UART_Bridge_Controller_NUMER-if00-port0",
  "baud": 38400,
  "stopBits": 2,
  "audio": "plughw:CARD=Device,DEV=0",
  "rf": true,
  "rfTransport": "auto",
  "rfUsbDevice": "/dev/ttyACM0",
  "rfUsbBaud": 1000000,
  "rbnConfig": "rbn.cfg",
  "keyerConfig": "keyer.json",
  "allowPower": true
}
```

- Pusty code uniemożliwia start. Adres 127.0.0.1 pozwala tylko na połączenia lokalne. Adres bind musi należeć do Pi.
- rf włącza wybrane źródło RF. `rfTransport` domyślnie ma wartość `auto`; tabela ID radia powyżej opisuje automatyczny wybór i zapasowe audio. Ustaw jawnie `ft4222`, `usbCdc` lub `rawUsb`, aby nadpisać automatyczny wybór sprzętu. allowPower pozwala osobie z tokenem włączać i wyłączać radio. `rf` i `allowPower` są domyślnie wyłączone w dostarczonym szablonie.
- Dla mostka RP2040 USB CDC ustaw `rfUsbDevice` na ścieżkę urządzenia szeregowego. Przy firmware `MODE_DIAG=0` pozostaw `INJECT_MARKER=1`; aplikacja składa ramki 4096-bajtowe. Port CDC otwierany jest z `rfUsbBaud` (domyślnie 1000000) oraz aktywnymi DTR/RTS. Dla firmware `MODE_DIAG=2` wybierz `rawUsb`; aplikacja synchronizuje się po oryginalnych 16 zerach na końcu każdej 4096-bajtowej transakcji SPI.
- Serwer uruchamia jeden strumień audio na żądanie. Kolejne audioStart zastępuje poprzedni strumień. Wybierz Opus przy ograniczonym łączu lub PCM do porównań.
- Tabela ID radia powyżej opisuje filtr zapasowego audio i syntetyczną oś widma.

## 6. Znak stacji i RBN

```sh
sudoedit /etc/raspremote/rbn.cfg
```

Wpisz swój znak w jednej linii, bez cudzysłowów i bez prefiksu CALL=. Pusty plik wyłącza korektę. Przy włączonej korekcie serwer używa znaku do logowania w RBN i uwzględnia spoty przy dekodowaniu w odbiorze CW. Po zmianie znaku zrestartuj raspremote.

## 7. Konfiguracja kluczowania

```sh
sudoedit /etc/raspremote/keyer.json
```

```json
{
  "bind": "192.168.1.50",
  "port": 7373,
  "remoteConfig": "remote.json",
  "chip": "/dev/gpiochip0",
  "gpio": 17,
  "dryRun": true
}
```

Ustaw ten sam adres Pi co w remote.json. Obie usługi czytają jeden token z pola code. Numer 17 oznacza BCM GPIO17, fizyczny pin 11 złącza Pi 3 B+. W trybie dryRun usługa obsługuje protokół bez przełączania pinu. Pozostaw ten tryb do pierwszego testu.

## 8. Start i kontrola

```sh
sudo python3 -m json.tool /etc/raspremote/remote.json >/dev/null
sudo python3 -m json.tool /etc/raspremote/keyer.json >/dev/null
sudo systemctl enable --now raspremote-keyer raspremote
systemctl is-enabled raspremote raspremote-keyer
systemctl is-active raspremote raspremote-keyer
ss -lntu | grep -E '53711|7373'
sudo journalctl -u raspremote -u raspremote-keyer -n 40 --no-pager
cd ~/MorseCONSOLE_REMOTE
sudo python3 deploy/check.py
```

Po kilku sekundach przy włączonym radiu oczekuj dwóch wyników enabled, dwóch active oraz trzech testów OK. Test czyta VFO przez CAT, sprawdza 850 próbek widma i wysyła PING do keyera. CHECK wskazuje tor do sprawdzenia. PING potwierdza działanie usługi, nie stan elektryczny pinu.

Z innego urządzenia w LAN połącz się z adresem Pi, portem TCP 53711 i tokenem. Porównaj VFO z wyświetlaczem radia, sprawdź kolejne ramki RF i uruchom odbiór audio. Przy wybranym UDP 53710 żądanie audioStart ma wartość `53710:opus`. Sprawdź odsłuch, następnie zakończ strumień przez audioStop. [Szczegóły protokołu](REMOTE_API.md).

## 9. Przejście na fizyczne kluczowanie

1. Przy odłączonym KEY przygotuj izolowany optycznie interfejs kluczujący. Wejście interfejsu musi być zgodne z GPIO 3,3 V. Zapewnij stan nieaktywny przy rozruchu przez rezystor pull-down. Nie podłączaj gniazda KEY bezpośrednio do GPIO.
2. W keyer.json zmień dryRun na false. Wykonaj `sudo systemctl restart raspremote-keyer`. Sprawdź dziennik i powtórz test PING.
3. Przy odłączonym radiu sprawdź na wyjściu interfejsu stan spoczynkowy, rytm krótkiego tekstu, przerwanie STOP i zachowanie po restarcie. Dopiero po tych próbach podłącz wyjście do KEY przy wyłączonym sprzęcie. Ustaw radio w trybie klucza prostego.
4. Pierwszą próbę wykonaj bez emisji RF. BK-IN steruje reakcją radia na klucz. Wyłączenie BK-IN nie blokuje impulsów GPIO. Zmiana BK-IN przez CAT wymaga odbioru i wolnego keyera.

## 10. Utrzymanie i rozwiązywanie problemów

Po zmianie tokena lub adresu zrestartuj obie usługi. Po aktualizacji źródeł powtórz kompilację i instalację z punktu 4. Prace wykonuj poza nadawaniem.

```sh
sudo systemctl restart raspremote-keyer raspremote
sudo journalctl -fu raspremote
# Ctrl+C kończy podgląd
sudo journalctl -fu raspremote-keyer
```

| Objaw | Co sprawdzić |
| --- | --- |
| Usługa restartuje się | JSON, długość tokena, adres bind w hostname -I i zajętość portów |
| CAT offline | Zasilanie, Enhanced, baud, stopBits, dostęp grupy dialout |
| Brak widma | rf, lsusb, biblioteka FT4222, reguła udev i grupa plugdev. Serwer odrzuca ramki starsze niż sekundę |
| Brak audio | ALSA i grupa audio. Przed osobnym testem arecord zatrzymaj raspremote, po teście uruchom ponownie. Sprawdź UDP po stronie odbiornika |
| PING działa, brak impulsów | dryRun, gpiod 2.x, grupa gpio, chip i numer BCM |
| BK-IN niedostępne | Stan RX, zajętość CAT, PING i kolejka keyera. Przy świadomej pracy bez usługi keyera ustaw keyerConfig na pusty ciąg w remote.json |

Po ponownym uruchomieniu Pi powtórz punkt 8 bez polecenia enable, aby potwierdzić autostart. Do zatrzymania usług i wyłączenia autostartu służy `sudo systemctl disable --now raspremote-keyer raspremote`.

[Informacja o danych CTY](lib/cty-LICENSE.txt)
