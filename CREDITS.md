# Credits

[DeviceMacro](README.md) stands on the work of these projects. Thank you.

The licenses of the parts that are in the program are in [THIRD-PARTY.txt](THIRD-PARTY.txt).

## Parts of the program

| What | Comes from |
| --- | --- |
| Playing and recording sounds | [NAudio](https://github.com/naudio/NAudio) |
| Recognizing sounds | SoundClicker by remon2208 |
| Recognizing speech | NVIDIA's Parakeet and Silero VAD, with ONNX Runtime |
| Separating vocals | The UVR-MDX-NET-Voc_FT model of [Ultimate Vocal Remover](https://github.com/Anjok07/ultimatevocalremovergui) by Anjok07 and its developers |
| Recognizing objects | The YOLOX-m network of [YOLOX](https://github.com/Megvii-BaseDetection/YOLOX) by Megvii |
| Removing the background of an image | [U2-Net](https://github.com/xuebinqin/U-2-Net) by Xuebin Qin and others |
| Icons for the keys of a Stream Deck | [Tabler Icons](https://github.com/tabler/tabler-icons) by Paweł Kuna |
| Barcodes and QR codes | [ZXing-C++](https://github.com/zxing-cpp/zxing-cpp) and [Zint](https://github.com/zint/zint) |
| Pressing a game controller | ViGEm Client and the [ViGEmBus](https://github.com/nefarius/ViGEmBus) driver, which you install yourself |

## Knowledge about the devices

These projects have found out how the devices work.

### Keyboards

| Device | Comes from |
| --- | --- |
| Corsair K95 | ckb-next, OpenRGB and [corsair-protocol](https://github.com/davidedg/corsair-protocol), by reverse engineering |
| Corsair K100, K55 RGB PRO, Vanguard Air 99 | [OpenLinkHub](https://github.com/jurkovic-nikola/OpenLinkHub) and ckb-next. Only facts were used, no code. |
| Logitech G915 | The sources of the Logitech mice below, and [these notes](https://gist.github.com/myaiexp/ce62498e0d702f2a3b289be58218822c) about its G-keys |
| Logitech G915 X | The OpenGHub-g915-910 project |
| Razer BlackWidow V4 Pro | [openrazer-win](https://pypi.org/project/openrazer-win/). Only facts were used, no code. |
| Keychron, Lemokey | [VIA](https://www.caniusevia.com/docs/specification) and QMK. Only facts were used, no code. |
| Microsoft SideWinder X4 | The Linux kernel for the keys, and [sidewinderd](https://github.com/tolga9009/sidewinderd) for the reports |
| Older Logitech keyboards (G11, G15, G510, G710+) and the G13 | The Linux kernel. Only facts were used, no code. |

### Mice

| Device | Comes from |
| --- | --- |
| Logitech mice (HID++ 2.0) | [Solaar](https://github.com/pwr-Solaar/Solaar), [libratbag](https://github.com/libratbag/libratbag) and [hidpp](https://github.com/cvuchener/hidpp) |
| Logitech MX Master 4 | Also [OpenLogi](https://github.com/AprilNea/OpenLogi) |
| Logitech G900, G PRO Wireless | [Piper](https://github.com/libratbag/piper) for the places of the buttons |
| Logitech M705, the old one | The Linux kernel for the buttons |
| Razer Naga Epic Chroma | [OpenRazer](https://openrazer.github.io) and [OpenMouse](https://www.npmjs.com/package/@openmouse/protocol). Only facts were used, no code. |
| Other Razer mice | [openrazer-win](https://pypi.org/project/openrazer-win/) for the buttons |
| SteelSeries mice | [rivalcfg](https://github.com/flozz/rivalcfg) |
| ASUS ROG Spatha X | [libratbag](https://github.com/libratbag/libratbag) |

### Controllers, wheels and flight sticks

| Device | Comes from |
| --- | --- |
| Logitech G27 | [new-lg4ff](https://github.com/berarma/new-lg4ff) for the forces, [ps5-wheel-adapter](https://github.com/Meudo31/ps5-wheel-adapter) for the order of the axes and buttons, and the Linux kernel for the other commands |
| Controllers of other makers, other wheels, flight sticks | [SDL](https://github.com/libsdl-org/SDL), [SDL_GameControllerDB](https://github.com/mdqinc/SDL_GameControllerDB), the Linux kernel, [these notes about wheels](https://docs.librecorsa.org/porting/wheel-hardware/), [hid-tmff2](https://github.com/Kimplul/hid-tmff2) and [Oversteer](https://github.com/berarma/oversteer) |
| The newer wheels | [LibreCorsa](https://docs.librecorsa.org/porting/wheel-hardware/) and [linux-steering-wheels](https://github.com/JacKeTUs/linux-steering-wheels). Only facts were used, no code. |

### Keypads, dials and pedals

| Device | Comes from |
| --- | --- |
| X-keys | [xkeys](https://github.com/SuperFlyTV/xkeys). Only facts were used, no code. |
| Griffin PowerMate | The Linux kernel. Only facts were used, no code. |

### Launchpad, Stream Deck and headset

| Device | Comes from |
| --- | --- |
| The Launchpad's own memory | [lpx64](https://github.com/benvantende/lpx64) by ben van 't ende and [ncc](https://github.com/taylordotfish/ncc) |
| Elgato Stream Deck | [Elgato](https://docs.elgato.com/streamdeck/hid/) and [python-elgato-streamdeck](https://github.com/abcminiuser/python-elgato-streamdeck) |
| Corsair Galleon 100 SD | [node-elgato-stream-deck](https://github.com/Julusian/node-elgato-stream-deck) |
| Ajazz AKP153, Mirabox HSV293S | [ajazz-control-center](https://github.com/Aiacos/ajazz-control-center) and [deck-commander](https://github.com/tysongf/deck-commander). Only facts were used, no code. |
| SteelSeries Arctis Nova Pro Wireless | [HeadsetControl](https://github.com/Sapd/HeadsetControl), [nova-chatmix-linux](https://github.com/Dymstro/nova-chatmix-linux) and [OpenChatMix](https://github.com/Omjihn/OpenChatMix) |
