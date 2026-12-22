[Polski](README.pl.md) · [English](README.md)

# FT-710 / FTDX10 server for Raspberry Pi

Build a standalone radio server using a Raspberry Pi 3 Model B+, Ethernet and Raspberry Pi OS Lite 32-bit (Trixie, armhf). Both services run in the background without a monitor or keyboard.

| Function | Radio connection | What the server does |
| --- | --- | --- |
| CAT | USB, CP2105 Enhanced | Full control for `ID0761;` (FTDX10) and `ID0800;` (FT-710); `ID0840;` supports read-only VFO frequencies |
| RF spectrum | USB, FT4222 or USB CDC raw SPI | Hardware frames for `0761`/`0800`; clearly marked audio-derived display frames for `0840`, other unsupported IDs or no CAT response |
| RX audio | USB Audio, ALSA | Captures mono audio at 48 kHz, decodes CW on the Pi and streams Opus or PCM |
| CW keying | GPIO17 through an isolated interface to KEY | A separate service handles keying commands. RX audio flows in one direction only |

## Behavior by CAT radio ID

| CAT response | Radio support | Audio and spectrum behavior |
| --- | --- | --- |
| `ID0761;` | FTDX10; full CAT control | With `rfTransport: "auto"`, selects the RP2040 USB CDC bridge and uses hardware RF frames. Audio is unfiltered. |
| `ID0800;` | FT-710; full CAT control | With `rfTransport: "auto"`, selects FT4222 and uses hardware RF frames. Audio is unfiltered. |
| `ID0840;` | Read-only CAT: `FA;`, `FB;` and `VS;` provide VFO frequencies; other radio controls are unavailable. | Uses the audio fallback: `audioStart` is filtered to 550–850 Hz (300 Hz wide, centered at 700 Hz). Full-band audio produces a marked synthetic 3 kHz spectrum centered on the active VFO, regardless of mode. |
| Any other ID or no CAT response | No VFO readback is available. | Uses the same filtered audio and synthetic spectrum, but with a 0–3000 Hz audio-frequency axis and no tuning marker. |

Audio-derived spectrum frames are display data, not actual RF measurements or IQ samples. The `frequencyHz` field marks the VFO center only when CAT readback is available; otherwise it is null. Explicit `rfTransport` values override automatic hardware selection but do not change the audio-fallback spectrum behavior for unsupported IDs.

## 1. Prepare the hardware and operating system

1. Gather the Pi, a power supply, a microSD card, Ethernet and a USB data cable. Leave the KEY cable disconnected until testing is complete.
2. In Raspberry Pi Imager, select your board and Raspberry Pi OS Lite **32-bit Trixie**. Set a hostname such as ft710, create a user and enable SSH with your public key. Write the image to the intended card.
3. Connect Ethernet and boot the Pi. Find its address on your router and reserve it using DHCP. Replace **192.168.1.50** throughout this guide with your Pi’s address. Connect with `ssh operator@192.168.1.50`, replacing operator with your username.
4. Connect the radio’s USB-B port to the Pi and turn on the radio in receive mode. Set USB CAT to 38400 baud and match the stop bits on both ends. The reference station uses two. Stop any other service using the CAT port or audio input.
5. Check the system and install the dependencies on the Pi.

```sh
cat /etc/os-release
dpkg --print-architecture
hostname -I
sudo apt update
sudo apt install git ca-certificates curl usbutils mono-devel libmono-system-web-extensions4.0-cil libmono-system-drawing4.0-cil alsa-utils libopus0 python3 python3-libgpiod
python3 -c 'import gpiod.line, gpiod; print(gpiod.request_lines)'
```

The expected architecture is **armhf**. The download script provides the ARMv7 hard-float library. An arm64 system requires a different library. Physical keying requires the gpiod 2.x API.

## 2. Network ports and traffic direction

| Protocol and destination port | Direction | Purpose |
| --- | --- | --- |
| TCP 22 | Administrator → Pi | SSH for installation and maintenance |
| TCP 53711 | Receiver → Pi | JSON requests, status, CAT, spectrum, decoded CW and audio start/stop |
| UDP 7373 | Receiver → Pi | Keying, PING and STOP. The CAT service also checks the keyer locally on this port |
| UDP e.g. 53710 | Pi → receiver | RX audio. The receiver selects a port from 1024–65535 in audioStart |
| TCP 7000 | Pi → telnet.reversebeacon.net | Optional RBN callsign correction |

Use a trusted LAN or encrypted VPN. The token travels in plain text. Restrict access to authorized devices and keep station ports off the public Internet. For VPN connections, ensure UDP traffic can return to the receiver. Allow incoming audio on the receiver’s chosen UDP port. The Pi uses the TCP peer address as the audio destination. Spectrum and CAT share the same TCP port.

## 3. Identify the radio interfaces

```sh
lsusb
ls -l /dev/serial/by-id/
arecord -l
ls -l /dev/gpiochip0
```

- **CAT** — locate the CP2105 Dual UART Bridge (10c4:ea70). The Enhanced interface on the reference station ends in `-if00-port0`. Copy the complete path for your device. The ttyUSB number can change after reboot.
- **RF** — run `lsusb -d 0403:601c`. The installer adds a udev rule for this FT4222 identifier.
- **RP2040 RF bridge (optional)** — find its USB CDC serial device under `/dev/serial/by-id/` or `/dev/ttyACM*`. The firmware's default `MODE_DIAG=0` sends framed 4096-byte packets; `MODE_DIAG=2` sends the same SPI bytes without USB frame markers.
- **Audio** — find the card name and device number in the arecord output. For card Device and device 0, use `plughw:CARD=Device,DEV=0`. Before starting the server, check the input level for five seconds.

```sh
arecord -D plughw:CARD=Device,DEV=0 -f S16_LE -c 1 -r 48000 -t raw -d 5 -V mono /dev/null
```

If only the CP2105 appears, check radio power, the cable and the USB device list after the FT-710 has fully started. The serial port alone does not confirm that spectrum and audio are available.

## 4. Download and install

Copy the complete project to ~/MorseCONSOLE_REMOTE on the Pi or run `git clone REPOSITORY_URL ~/MorseCONSOLE_REMOTE` with the actual GitHub URL. Run all remaining commands on the Pi.

```sh
cd ~/MorseCONSOLE_REMOTE
sh build.sh
sh deploy/fetch-ft4222.sh
sudo sh deploy/install.sh
ldd /opt/raspremote/lib/libft4222.so
```

The build produces RaspRemote.exe, which runs under Mono on Linux. The script downloads [LibFT4222 from the usbio archive](https://github.com/strongtek/usbio/tree/main/imports/linux/libft4222-linux-1.4.4.188/build-arm-v7-hf) and verifies its SHA-256 checksum. Stop if verification fails. Check the ldd output for “not found” entries. See the [FTDI documentation](https://ftdichip.com/software-examples/ft4222h-software-examples/).

The installer creates the raspremote system account, copies the software to /opt/raspremote, installs the USB rule, sets the library path and registers both services. Configure the station before the first start. The installer preserves existing files in /etc/raspremote.

## 5. Pairing token, CAT, spectrum and audio

Generate a private eight-character token using uppercase letters and digits. Keep station configuration files out of the repository.

```sh
python3 -c 'import secrets,string; print("".join(secrets.choice(string.ascii_uppercase+string.digits) for _ in range(8)))'
sudoedit /etc/raspremote/remote.json
```

Enter the generated token in code, set bind to the Pi’s address and replace cat with your actual device path. Match audio to the arecord output.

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

- An empty code prevents startup. The address 127.0.0.1 only accepts local connections. The bind address must belong to the Pi.
- rf enables the selected RF transport. `rfTransport` defaults to `auto`; see the radio ID table above for automatic selection and audio fallback. Set `ft4222`, `usbCdc`, or `rawUsb` explicitly to override automatic hardware selection. allowPower lets anyone with the token turn the radio on and off. Both `rf` and `allowPower` default to false in the supplied template. Remote power-on requires DC power and an available USB/CAT interface in standby.
- For the RP2040 USB CDC bridge, use `rfUsbDevice` for its serial device. With firmware `MODE_DIAG=0`, keep `INJECT_MARKER=1`; the app assembles the framed 4096-byte packets. CDC opens at the configured `rfUsbBaud` (default 1000000) with DTR/RTS asserted. For firmware `MODE_DIAG=2`, choose `rawUsb`; the app resynchronizes using the original 16 zero bytes at the end of each 4096-byte SPI transfer.
- The server provides one audio stream on request. Each audioStart replaces the previous stream. Use Opus for limited bandwidth or PCM for comparison.
- See the radio ID table above for the fallback audio filter and synthetic spectrum axis.

## 6. Station callsign and RBN

```sh
sudoedit /etc/raspremote/rbn.cfg
```

Enter your callsign on one line without quotes or a CALL= prefix. Leave the file empty to disable correction. When enabled, the server uses your callsign to log in to RBN and uses spots to assist CW decoding during reception. Restart raspremote after changing the callsign.

## 7. Configure CW keying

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

Use the same Pi address as in remote.json. Both services read the same token from code. BCM GPIO17 is physical pin 11 on the Pi 3 B+ header. Leave dryRun enabled for the first test. The keyer will process protocol messages without driving the pin.

## 8. Start and verify the services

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

With the radio on, allow a few seconds for startup. Expect two enabled results, two active results and three OK checks. The script reads the VFOs via CAT, checks for 850 spectrum samples and sends PING to the keyer. CHECK identifies a path to investigate. PING confirms that the service responds. Verify the electrical output separately.

From another device on the LAN, connect using the Pi address, TCP port 53711 and token. Compare the VFO readings with the radio display, check successive RF frames and start receiving audio. For UDP port 53710, set the audioStart value to `53710:opus`. Listen to the stream, then send audioStop. See the [protocol reference in Polish](REMOTE_API.md).

## 9. Enable physical keying

1. With KEY disconnected, prepare an optically isolated keying interface with a 3.3 V GPIO-compatible input. Use a pull-down resistor to keep the output inactive during boot. Never wire the KEY jack directly to GPIO.
2. Set dryRun to false in keyer.json. Run `sudo systemctl restart raspremote-keyer`. Check the journal and repeat the PING test.
3. With the radio disconnected, verify the interface’s idle output, timing of a short message, STOP response and behavior after reboot. Once these checks pass, power down the equipment before connecting the interface output to KEY. Configure the radio for a straight key.
4. Perform the first test without RF transmission. BK-IN controls how the radio responds to keying. Turning BK-IN off still allows GPIO pulses. Changing BK-IN via CAT requires receive mode and an idle keyer.

## 10. Maintenance and troubleshooting

Restart both services after changing the token or bind address. After updating the source, repeat the build and installation in section 4. Perform maintenance while the station is idle.

```sh
sudo systemctl restart raspremote-keyer raspremote
sudo journalctl -fu raspremote
# Ctrl+C stops live output
sudo journalctl -fu raspremote-keyer
```

| Symptom | What to check |
| --- | --- |
| Service keeps restarting | JSON syntax, token length, bind address in hostname -I and port conflicts |
| CAT offline | Radio power, Enhanced interface, baud, stopBits and dialout group access |
| No spectrum | rf, lsusb, FT4222 library, udev rule and plugdev group. The server discards frames at least one second old |
| No audio | ALSA and audio group access. Stop raspremote before testing with arecord and restart it afterwards. Check UDP on the receiver |
| PING works but no pulses | dryRun, gpiod 2.x, gpio group, chip and BCM pin number |
| BK-IN unavailable | Receive mode, CAT activity, PING and keyer queue. If deliberately running without the keyer service, set keyerConfig to an empty string in remote.json |

After rebooting the Pi, repeat section 8 without the enable command to confirm automatic startup. To stop both services and disable automatic startup, run `sudo systemctl disable --now raspremote-keyer raspremote`.

[CTY data notice](lib/cty-LICENSE.txt)
