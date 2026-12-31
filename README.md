# MorseCONSOLE Remote 0.4: installation on a Raspberry Pi

[Polski](README_pl.md)

This guide takes you from an empty memory card to a working station. You can copy the commands as they are. Replace only these words:

| In the command | Enter |
| --- | --- |
| `USERNAME` | the account name you set in Raspberry Pi Imager |
| `IP_ADDRESS` | the address of the Raspberry Pi in your network, e.g. from the device list in your router |

## What you need

* A Raspberry Pi with a memory card, a good power supply and Internet access.
* A radio from the table at the end and a USB cable for CAT control.
* Audio from the radio: over the radio's USB, a USB sound card or a PCM1808 converter.
* A Windows, macOS or Linux computer in the same network.
* The file `MorseCONSOLE-Remote-0.4-armhf.tar.gz`.
* The MorseCONSOLE REMOTE client on the device you will operate from.

| Raspberry Pi | Status |
| --- | --- |
| 3 B+ | tested |
| The original Raspberry Pi 1, Zero and Zero W (ARMv6) | does not work |
| Others with an ARMv7 or newer processor | not tested |
| 5 with a PCM1808 converter | does not work, use USB audio |

## Safety

* **Anyone who knows the pairing code can control the radio, including starting transmission.** The CAT terminal and turning the radio on and off from the client are allowed by default. You can change this in step 7.
* The connection is not encrypted. Use it only in a trusted local network or over a VPN. Do not forward ports from the Internet.
* Once running, the GPIO keyer can key the transmitter. It is off after installation. Leave it off until step 9.
* Use a dummy load for the first tests.

## 1. Prepare the memory card

In [Raspberry Pi Imager](https://www.raspberrypi.com/software/) choose your model and **Raspberry Pi OS Lite (32-bit)**, version **Trixie**. It is usually in the "Raspberry Pi OS (other)" group. The 64-bit and Legacy (Bookworm) versions will not work.

In the system settings enter a username and password, enable SSH, and add your Wi-Fi details if you do not use a network cable. Write the card, insert it into the Raspberry Pi and turn on the power.

Find the address of the Raspberry Pi in your router and reserve it (DHCP) so that it does not change.

The installer is only for a fresh system. It does not update an earlier installation of MorseCONSOLE Remote.

## 2. Copy the archive and log in

On your computer open a terminal (on Windows: PowerShell) and go to the folder with the downloaded archive. If it is in Downloads:

```sh
cd ~/Downloads
```

The next commands are the same on Windows, macOS and Linux:

```sh
scp MorseCONSOLE-Remote-0.4-armhf.tar.gz USERNAME@IP_ADDRESS:
```

```sh
ssh USERNAME@IP_ADDRESS
```

At the first connection confirm the key by typing `yes`. Nothing appears on the screen while you type the password. **From here on, run all commands in this window, on the Raspberry Pi.**

## 3. Extract and check

```sh
tar -xzf MorseCONSOLE-Remote-0.4-armhf.tar.gz
cd MorseCONSOLE-Remote-0.4
```

If you have the file `RASPBERRYPI_Installer-0.4.zip`, run `sudo apt-get update`, `sudo apt-get install -y unzip` and `unzip RASPBERRYPI_Installer-0.4.zip` instead of `tar`. The contents are the same.

```sh
sha256sum -c SHA256SUMS
```

Every file must show `OK`. If even one does not match, copy the archive again.

```sh
dpkg --print-architecture
grep VERSION_CODENAME /etc/os-release
```

The result must contain `armhf` and `trixie`. Anything else means the wrong system is on the card. Go back to step 1.

## 4. Install

Run **one** of these two commands.

Yaesu FT-710 with an FT4222 spectrum adapter:

```sh
sudo sh install.sh --ft4222
```

Any other station:

```sh
sudo sh install.sh
```

The installer downloads the packages it needs from the Internet. At the end it should print:

```text
Installed. Services remain stopped. Next: sudo morseconsole-config
```

## 5. Test the software without a radio

In the same directory, without `sudo`:

```sh
python3 test-local.py
```

You should see five lines starting with `OK`: `CAT 2 default`, `neural 2.2`, `standard 1.0`, `hybrid 1.0` and `audio FFT`. Messages about missing CAT are normal here.

## 6. Configure the station

Connect the radio to the Raspberry Pi, turn it on and leave it receiving. Run:

```sh
sudo morseconsole-config
```

Move with the arrow keys and Tab, and select with Enter. Changes are saved at once.

If you use a PCM1808, go to [PCM1808 converter](#pcm1808-converter) first. Otherwise choose **Wizard**. The Back button skips a step.

1. **Radio model**: manufacturer and model.
2. **CAT port**: the radio's port, preferably a name with a serial number. If a Yaesu radio shows two CP2105 ports, choose the one with `if00`. **The port with `if01` is for PTT and keying, and opening it may start transmission.**
3. **Detect radio**: the program asks the radio for its model and checks the baud rate. It does not transmit.
4. **RF spectrum**: your spectrum adapter or `No adapter`. Some Icom radios supply the spectrum themselves. For other radios the program tells you that it will show a spectrum made from the audio.
5. **Sound card**: the card with the radio's audio. A card built into the radio is often named `CODEC`.
6. **Wi-Fi**: `Leave as it is` if the network already works.
7. **Server address**: the address of the Raspberry Pi in your network. The client cannot connect to `127.0.0.1`.
8. **Pairing code**: `Generate a new code`. Write it down, you will need it in the client.
9. **RBN**: your callsign if you want to use the Reverse Beacon Network. An empty field disables RBN.
10. **Services**: use the space bar to select **Server and CW decoder** and **Radio driver**. Leave **GPIO keyer** unselected. Choose Apply.

The program confirms the start with `Services are running`.

## 7. Check the audio and permissions

In the same program:

* **Audio → Test: record 3 seconds and measure the level** measures the level. You should see `The card delivers audio`. Change the level of a USB card in **Input level**. If the signal is too strong, lower it in the radio too.
* **Network and access → CAT terminal** turns off sending arbitrary commands to the radio.
* **Network and access → Radio power** forbids turning the radio on and off from the client. It does not restrict the CAT terminal.
* **GPIO keyer → BK-IN check**: if you will not use the GPIO keyer, answer that the station does not use it.
* **Check settings** lists problems in the settings.

Choose **Finish**. If the program asks to restart the services, agree.

## 8. Restart and connect

```sh
sudo reboot
```

After about a minute log in again with `ssh` and check the services:

```sh
systemctl is-active raspremote-trx raspremote
```

There should be two lines saying `active`. Then:

```sh
sudo morseconsole-config --check
```

The expected result is `No problems found in the settings.` Lines marked `Note` are remarks, and `ERROR` must be fixed.

In the REMOTE client enter the address of the Raspberry Pi, TCP port `53711` and the pairing code. Set the radio to CW and check the frequency, audio, spectrum and decoded text.

## 9. Optional: GPIO keyer

The keyer lets you send CW from the client through a GPIO output of the Raspberry Pi. The default is **GPIO17, which is pin 11 of the header**. A high level means transmit. Do not connect the GPIO directly to the key jack of the radio. Use an interface circuit, e.g. with an optocoupler.

1. Disconnect the transmitter from the circuit.
2. In `sudo morseconsole-config` open **GPIO keyer** and check the GPIO number. For a trial you can choose `Dry run, no keying` in **Output**. The keyer then receives characters but does not drive the output.
3. In **Services → Choose which services should run** also select **GPIO keyer** and confirm the warning. Leave the other two services selected.
4. Check the circuit and polarity. The output must be low when idle.
5. If you used the dry run, choose `Keying through GPIO` in **Output**, and agree to restart the service when you leave the program.
6. Only now connect the radio, with a dummy load at first.

The keyer port in the client is UDP `7373`.

## PCM1808 converter

The PCM1808 replaces a USB sound card. It does not work on a Raspberry Pi 5.

1. In `sudo morseconsole-config` choose **Audio → PCM1808 converter → Converter**. If the module has no oscillator of its own, choose the clock from GPIO4. Agree to use the PCM1808 as the audio source.
2. Leave the program, decline the restart and shut down the Raspberry Pi with `sudo poweroff`. Disconnect the power.
3. Connect the module:

| Module | Header pin | Signal |
| --- | --- | --- |
| 5V | 2 | 5 V |
| 3.3V | 1 | 3.3 V |
| GND | 6 | ground |
| BCK | 12 | GPIO18 |
| LRC (LRCK) | 35 | GPIO19 |
| OUT (DOUT) | 38 | GPIO20 |
| SCK (SCKI) | 7 | GPIO4, leave unconnected if the module has its own oscillator |
| MD0 and MD1 | 17 | 3.3 V |
| FMT | 39 | ground |

4. Connect the radio's audio to LIN and ground, at most 3 V peak to peak. Do not use a loudspeaker output directly. Never connect 5 V to a GPIO.
5. Turn on the power, log in and go back to step 6. Leave `pcm1808` selected in **Sound card**. In the audio test the peak should be between -20 and -6 dB. Set the gain in **PCM1808 converter → Gain**.

## Wi-Fi in the field

The menu **Wi-Fi → Access point** creates the Raspberry Pi's own network, by default with the address `10.42.0.1`. The built-in adapter cannot create a network and be connected to another one at the same time.

Confirm every change with **Keep**. Without it the previous settings return after 5 minutes. If the change interrupts SSH, join the new network and run `sudo morseconsole-config` again within 5 minutes. Enter the new server address in the client too.

## If something does not work

| Symptom | What to do |
| --- | --- |
| `Requires Raspberry Pi OS 32-bit Trixie` | A different system is on the card. Go back to step 1. |
| `ARMv7 or newer required` | This Raspberry Pi model is not supported. |
| `Fresh install only` or `Existing raspremote account or group` | MorseCONSOLE Remote is already here, or an earlier installation was interrupted. Prepare the card again. Copy your settings from `/etc/raspremote` first. |
| Download error during installation | Check the Internet connection and run the same command again. |
| The radio does not answer | Check that it is on, that the right CAT port is selected and that the baud rate in the radio's menu is the same. |
| `Almost silence` in the audio test | Check the selected card, the level in the radio and **Input level**. |
| The client does not connect | Check the address, port and code. **Server address** must not be `127.0.0.1`. Both devices must be in the same network or VPN. |
| Stuttering or audio dropouts | Run `vcgencmd get_throttled`. A result other than `throttled=0x0` usually means a weak power supply or cable, or overheating. |

Service log:

```sh
sudo journalctl -u raspremote-trx -u raspremote -u raspremote-keyer -n 60 --no-pager
```

When you report a problem, include this output, the Raspberry Pi model and the radio model. Do not share the pairing code. The log may be lost after a restart, so save it first.

## Supported radios

| Manufacturer | Models | RF spectrum |
| --- | --- | --- |
| Yaesu | FT-710 | from an FT4222 adapter |
| Yaesu | FTDX10 | from an RP2040 adapter https://github.com/rysiekuk/FTDX10_RP2040_SPI_USB |
| Yaesu | FT-891, FT-991, FT-991A, FTDX101D, FTDX101MP | none, spectrum from audio |
| Icom | IC-705, IC-7300, IC-7300MK2, IC-7610, IC-7760, IC-9700 | from the radio over USB - not tested |
| Icom | IC-7100, IC-7600, IC-9100 | none, spectrum from audio |
| Kenwood | TS-480SAT, TS-480HX, TS-590S, TS-590SG, TS-890S | none, spectrum from audio |
| Elecraft | K3/K3S, K4, KX2, KX3 | none, spectrum from audio |
| QRP Labs | QMX | none, spectrum from audio |
| Xiegu | G90, X6100/X6200 | none, spectrum from audio |

Support for radios other than the FT-710 and FTDX10 was written from their CAT documentation and tested only with simulators.

The spectrum of Icom radios needs **CI-V USB Port: Unlink from [REMOTE]** and **CI-V USB Baud Rate: 115200** in the radio's CI-V menu.

Editing the files by hand and other details are described in `README.en.md` in the `MorseCONSOLE-Remote-0.4` directory.
