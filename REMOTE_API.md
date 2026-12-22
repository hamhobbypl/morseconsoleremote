# Raspberry Pi — protokół serwera FT-710

Host stacji obsługuje Yaesu FT-710. Klient może działać na dowolnej platformie z TCP, UTF-8 i JSON.

## Konfiguracja

Konfigurację usług i portów opisuje [instrukcja instalacji](README.pl.md). Kod z /etc/raspremote/remote.json jest przesyłany jawnie. Używaj zaufanego LAN lub szyfrowanego VPN.

Sterowanie zasilaniem wymaga allowPower=true, zasilania DC oraz dostępnego USB/CAT w trybie oczekiwania.

Kod parowania ma osiem znaków z zakresu A–Z i 0–9. Użyj go w polu token każdego żądania TCP.

## Automatyczne zestawianie audio

1. Klient wybiera lokalny port UDP, np. 53710 i wysyła żądanie z tym samym kodem parowania co przy odczycie stanu: `{"token":"AB12CD34","op":"audioStart","value":"53710:opus"}`. Dla PCM podaj `53710:pcm`.
2. Host ustala adres docelowy z adresu klienta po TCP. Nie trzeba wpisywać IP klienta na hoście. Odpowiedź: `{"ok":true,"data":{"token":"GUID","codec":"opus","protocol":2,"port":53710}}`.
3. Odbieraj UDP na uzgodnionym porcie i sprawdzaj GUID sesji w nagłówku MRA v1 (PCM) lub v2 (Opus).
4. Wyślij `audioStop` bez value z tego samego adresu IP, aby zakończyć strumień. Serwer obsługuje jeden strumień. Kolejne audioStart zastępuje poprzedni strumień. Zatrzymanie usługi zatrzymuje również audio.

TCP służy do negocjacji, a dźwięk nadal płynie przez UDP. Zapora klienta musi dopuszczać UDP na wybranym porcie.


## Wymiana wiadomości

Jedno połączenie TCP = jedno żądanie i jedna odpowiedź. Wyślij obiekt JSON w UTF-8 zakończony LF. Host odsyła JSON zakończony LF i zamyka połączenie. Limit żądania 512 bajtów przed LF, czas na przesłanie 1,5 s. Wszystkie wartości pól żądania są napisami. Token porównywany jest dokładnie. Przykład:

```json
{"token":"TOKEN_Z_HOSTA","op":"frequencyA","value":"7025000"}
```

Powodzenie: `{"ok":true,"data":{"queued":true}}`. Kolejkowanie nie oznacza potwierdzenia przez radio. Po poleceniu sprawdź wynik przez `state`. Błąd: `{"ok":false,"error":"Unauthorized"}`. Pole error jest opisem do prezentacji. Limit czasu klienta ok. 4 s. Po timeout polecenia sprawdź stan przed ponownym wysłaniem.

| op | value | Działanie |
| --- | --- | --- |
| state | pomiń | Stan radia i ostatni tekst dekodera |
| spectrum | pomiń | Ostatnia świeża klatka RF albo null |
| frequencyA / frequencyB | całkowite Hz jako napis | Ustaw częstotliwość VFO A/B |
| vfo | A / B | Wybierz aktywny VFO |
| split | on / off | Ustaw SPLIT |
| mode | CW-U / CW-L | Ustaw tryb CW |
| filter | całkowite Hz jako napis | Ustaw szerokość filtru CW spośród szerokości radia |
| rfPower | 5–100 jako napis | Ustaw moc RF w watach |
| power | on / off | Włącz lub wyłącz radio przez CAT, jeśli host udzielił uprawnienia |

Sterowanie przechodzi przez istniejące kolejki CAT. Strojenie i zmiany ustawień wymagają świeżego stanu CAT i odbioru. Serwer przyjmuje wyłącznie powyższe operacje. API nie zawiera kluczowania TX.

## Dane stanu

- version: liczba 1, wersja API.
- online: świeży stan CAT. power: on, off lub unknown. busy: CAT obsługuje moc lub TX. allowPower: uprawnienie do włączenia i wyłączenia.
- aHz, bHz: częstotliwości w Hz. vfo: A/B. split: boolean. mode: kod CAT jako napis, 3 dla CW-U, 7 dla CW-L.
- tx: liczba z CAT, 0 to RX. meter: surowy S-meter. filterHz: szerokość CW w Hz. rfWatts: zadana moc. powerRaw i swrRaw: surowe odczyty mierników TX, mogą przedstawiać ostatni odczyt. Wartość -1 oznacza niedostępny pomiar. Pola CAT mają null przy braku świeżego stanu.
- decoded: końcówka tekstu dekodera, do 2048 jednostek UTF-16. Aktualizuj jako snapshot.
- Dla CAT ID `0840` stan `online` oznacza połączenie CAT; serwer odczytuje tylko `aHz`, `bHz` i `vfo`. Pozostałe pola wymagające obsługiwanego ID mają wartość null, a operacje sterujące radiem nie są dostępne.
- Opcjonalne pola RBN w odpowiedzi `state` od wersji klienta 0.8
  - `rbnStatus` przyjmuje OFF, WAIT, LIVE lub OFFLINE. `rbnFresh` podaje liczbę znaków z ostatnich 120 sekund, a `rbnNear` liczbę z nich w granicach ±200 Hz od aktywnego VFO.
  - `rbnEnabled` oznacza, że serwer obsługuje korektę dla bieżącego odbioru CW. Klient nie powinien wtedy powtarzać korekty lokalnie.
  - `rbnMarks` zawiera rozdzielone spacjami pary `odległość:znak`. Dla `CQ SP1ABC ` wpis `7:SP1ABC` wskazuje początek znaku siedem jednostek UTF-16 przed końcem tekstu. Przed wyróżnieniem sprawdź zgodność znaku z tekstem. Korekta RBN jest sugestią, a nie potwierdzeniem odbioru.

## Widmo i wodospad

Klatka RF zawiera startHz, spanHz, frequencyHz (znacznik strojenia), mode (kod trybu scope), receivedUtc (ISO 8601 UTC) i levels (Base64). Po dekodowaniu levels jest tablicą bajtów 0–255 od lewej do prawej. Są to poziomy względne, nie dBm. Częstotliwość binu i wynosi startHz + i × spanHz / (N − 1). Odrzuć klatkę bez poprawnej osi lub z mniej niż dwoma binami. data ma wartość null przy braku klatki z ostatniej sekundy.

Gdy CAT nie rozpoznaje pełnej obsługi radia o ID `0800` lub `0761` (brak odpowiedzi, ID nieobsługiwane albo ID `0840`), `audioStart` nadal udostępnia audio z wejścia Raspberry Pi, ale z filtrem pasmowym 550–850 Hz (300 Hz szerokości, środek 700 Hz). Dla ID `0840` host odczytuje wyłącznie VFO przez `FA;`, `FB;` i `VS;`; nie wykonuje pozostałych poleceń radiowych. Operacja `spectrum` zwraca pełnopasmowe widmo audio z 850 binami i metadanymi `source: "audio"`, `synthetic: true`, `mode: -1`. Jeśli bieżący VFO jest dostępny, `axis: "rf-synthetic"` ustawia `spanHz: 3000`, `startHz: frequencyHz - 1500` i `frequencyHz` na środku VFO — niezależnie od trybu. To wyłącznie sztuczne odwzorowanie osi do wyświetlania, nie rzeczywiste pomiary RF ani próbki IQ. Jeśli częstotliwości VFO brak, `axis: "audio"` ustawia oś 0–3000 Hz i `frequencyHz: null`, bez fałszywego znacznika strojenia. Brak pola `source` oznacza sprzętową klatkę RF. Po rozpoznaniu ID `0800` lub `0761` zachowanie sprzętowych klatek RF pozostaje bez zmian. `audioStart` nadal wybiera Opus lub PCM przez parametr codec.

`rfTransport: "auto"` domyślnie wybiera `usbCdc` dla CAT ID `0761` (FTDX10) i `ft4222` dla ID `0800` (FT-710). Dla ID `0840`, innych nieobsługiwanych ID i braku odpowiedzi CAT nie wybiera sprzętowego transportu RF; używa zapasowego widma audio opisanego powyżej. Można nadpisać wybór sprzętu przez jawne `ft4222`, `usbCdc` lub `rawUsb`, ale nie zmienia to źródła widma zwracanego dla nieobsługiwanego ID. `usbCdc` odbiera przez mostek RP2040 ramki 4096-bajtowe; firmware musi włączyć marker końcowy (`INJECT_MARKER=1`). `rawUsb` odbiera te same ramki SPI bez znacznika USB i synchronizuje się po oryginalnych 16 zerach w bajtach 4080–4095. Oba transporty USB używają tych samych metadanych osi i poziomów. Ustaw `rfUsbDevice` zgodnie z konfiguracją urządzenia.

Rysuj widmo z najnowszej klatki. Do wodospadu dodawaj jedną linię na nowy receivedUtc, a po zmianie osi dostosuj albo wyczyść historię. Klient utrzymuje historię lokalnie. Na start odpytywanie state 2–5 razy/s i spectrum 5–10 razy/s, bez nakładających się żądań. Przy kliknięciu sterowania daj mu pierwszeństwo przed następnym odczytem widma. Przy błędach sieci wstrzymaj odpytywanie na chwilę i oznacz stan jako nieaktualny.

## Preamp i sprzętowy tryb widma

API nadal ma version=1. Odczyt state zawiera opcjonalne liczby preamp (0 IPO, 1 AMP1, 2 AMP2) i scopeMode (kod CAT: 0/3/4 CENTER, 1/6/7 CURSOR, 2/9/10 FIX). null lub -1 oznacza niedostępność. Polecenia preamp przyjmują napis "0", "1" lub "2", a scopeMode napis "0" (CENTER) albo "1" (CURSOR). Potwierdzeniem jest kolejny odczyt state. Pole spectrum.mode pochodzi z klatki USB, więc podczas zmiany przejściowo może różnić się od CAT. Do rysowania używaj osi z tej samej klatki co levels.

### Oś klatki RF

- Bin i z 850 próbek ma częstotliwość startHz + i × spanHz / 849. startHz i spanHz są już przeliczone przez hosta. nominalSpanHz to nastawa zakresu w radiu, np. 20 000 Hz. spanFromCat sygnalizuje wykorzystanie podpowiedzi CAT przy nieznanym indeksie zakresu w USB.
- Dla trybów 4 (CENTER), 7 (CURSOR) i 10 (FIX) host liczy spanHz = round(nominalSpanHz × 849 / 790). W innych obsługiwanych wariantach używa zakresu nominalnego.
- CENTER 4 kotwiczy środek skali na częstotliwości ramki. Początek to frequencyHz − floor(spanHz / 2).
- CURSOR 7 odczytuje nominalny lewy brzeg z metadanych USB i odejmuje floor((spanHz − nominalSpanHz) / 2). Znacznik frequencyHz może być poza środkiem. Taką samą korektę lewego brzegu stosuje FIX 10.
- Dla wariantów 1, 2 i 6–10 host korzysta z lewego brzegu z metadanych. Warianty 1, 2, 6, 8 i 9 nie dostają korekty szerokości ani brzegu w obecnym parserze.
- Przykład 20 kHz w trybach 4 i 7 daje spanHz 21 494 Hz. CENTER umieszcza lewy brzeg 10 747 Hz poniżej frequencyHz. CURSOR umieszcza lewy brzeg 747 Hz poniżej lewego brzegu nominalnego z klatki.

Klient nie powinien powtórnie mnożyć spanHz lub automatycznie centrować klatki CURSOR na VFO. Podczas lokalnego przesuwania widoku częstotliwości spoza odebranego zakresu pozostają bez danych.

## Sprzętowy RF span

state.spanIndex zawiera ostatni indeks odczytany przez CAT (0–9) lub null bez aktualnego CAT. Wartość -1 oznacza niedostępny odczyt. Indeksy odpowiadają pełnym zakresom nominalnym 1, 2, 5, 10, 20, 50, 100, 200, 500 i 1000 kHz. Aby zadać 20 kHz, wyślij {"token":"AB12CD34","op":"span","value":"4"}. Polecenie wymaga RX i aktywnego CAT. Po odpowiedzi queued sprawdź state.spanIndex. Polecenie zastępuje oczekujące przywracanie zakresu przy starcie.

RF span zmienia zakres w radiu. Local zoom jest funkcją klienta. Do rysowania używaj nadal startHz i spanHz z otrzymanej klatki, np. 53 734 Hz rzeczywistej osi przy nominalnych 50 kHz w trybach 4, 7 i 10.

## BK-IN

state.data.breakIn jest booleanem lub null, jeśli brak odczytu. Operacja breakIn przyjmuje value "on" lub "off" i po potwierdzeniu przez CAT zwraca {"ok":true,"data":{"breakIn":true}} albo analogiczne false. W razie przekroczenia czasu odczytaj ponownie state. Sterowanie wymaga RX. Pi dodatkowo sprawdza kolejkę i stan GPIO, jeśli ma plik keyer.json. Wersja protokołu pozostaje 1.
