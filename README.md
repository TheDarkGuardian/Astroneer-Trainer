<a id="turkce"></a>

# Astro Wand — Astroneer Trainer (WPF / UE4)

> 🌐 **English Documentation:** Looking for the English guide? **[Click here to jump directly to the English section ↓](#english)** *(or scroll down below the Turkish documentation).*

**Astroneer (Steam / UE4 x64)** için C# ve **.NET 10 WPF** ile geliştirilmiş, **dinamik Unreal Engine 4 Reflection** tabanlı, Türkçe arayüzlü modern masaüstü trainer ve şeffaf **Tracer Overlay (ESP)** uygulaması.

[![License: MIT](https://img.shields.io/badge/License-MIT-amber.svg)](LICENSE)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20(x64)-blue)
![Framework](https://img.shields.io/badge/.NET-10.0%20WPF-purple)
![Game](https://img.shields.io/badge/Game-Astroneer%20(Steam%20UE4)-orange)

![Astro Wand — Astroneer Trainer](assets/preview.png)

---

## Öne Çıkan Özellikler

- **🧭 Tracer Overlay (ESP & Konum Sabitleme — Tek Oyunculu & Çok Oyunculu)**
  - Oyun penceresinin üzerine oturan şeffaf, tıklama geçiren (*click-through*) WPF overlay
  - Kaynaklar, Platformlar ve Ruby nesneleri için 3B→2B takip, mesafe göstergesi ve iz çizgileri (*Tracer Lines*)
  - Ayarlanabilir tarama mesafesi (`25 m – 500 m`)
  - **Mevcut Konumu Sabitle (Waypoint)** ve tüm işaretçileri tek tıkla temizleme (oturumlar arası otomatik kaydedilir)
- **❤️ Oyuncu (Tek Oyunculu / Host)**
  - Sınırsız Sağlık, Sınırsız Oksijen (+ Oksijen Tüketim Çarpanı `0.0x – 2.0x`), Sınırsız Enerji
  - Düşme Hasarı Yok, Sınırsız Jetpack & İtici Yakıtı
  - Sınırsız Bayt ve tek tıkla **Özel Bayt Ekleme** (`+500` – `+1.000.000`)
- **📦 Envanter & Oluşturucu (Spawner — Tek Oyunculu / Host)**
  - **40+ Kaynak ve Atmosfer Gazı** (Doğal, İşlenmiş, Kompozit, Hidrazin ve Gazlar — `1–8` adet)
  - **45+ Eşya, Arazi Modu, Makine ve Araç** (QT-RTG, Hoverboard, VTOL, Büyük Gezici, Büyük Mekik, Depolama Siloları vb. — `1–5` adet ve **Paketlenmiş / Packaged** oluşturma seçeneği)
  - Tek tıkla Bağ Demeti (*Tether Bundle*) ve Hızlı Oluşturma (*Quick Spawn*) butonları
- **⛏️ Arazi & Üretim**
  - **Hızlı Arazi Aracı** *(Tek Oyunculu & Çok Oyunculu)* (+ Kazma Hızı `1.0x – 10.0x`, Fırça Boyutu `0.5x – 3.0x`, Menzil `1.0x – 2.5x`)
  - **Arazi Sertliğini Yoksay** (*Ignore Terrain Hardness*) *(Tek Oyunculu & Çok Oyunculu)*
  - Hızlı Sırt Çantası Üretimi, Ücretsiz Sırt Çantası Üretimi ve Ücretsiz & Hızlı Dünya Yazıcıları *(Tek Oyunculu / Host)*
- **🚀 Fizik & Oyun**
  - **Süper Zıplama** (`1.0x – 4.0x`), **Süper Hız** (Yürüme `1.0x – 5.0x` & Koşma `1.0x – 4.0x`), **Düşük Yerçekimi** (`0.1x – 2.0x`) *(Tek Oyunculu & Çok Oyunculu — Host olunmadığında ölüm riski taşır, aşağıdaki uyarıya bakın)*
  - Oyun Hızı (*Game Speed*) ve Işık Yoğunluğu (*Light Intensity*) çarpanları
- **⚙️ Akıllı Oturum Algılama & Kullanım Kolaylığı**
  - **Tek Oyunculu / Host** ve **Çok Oyunculu İstemci (Client)** ayrımını otomatik algılar; yalnızca host yetkisi gerektiren özellikleri (Sağlık, Oksijen, Enerji, Düşme Hasarı Yok, Bayt, Spawner, Üretim vb.) istemci oturumlarında kapatırken **Tracer Overlay**, **Hızlı Arazi Aracı**, **Arazi Sertliğini Yoksay** ve **Fizik hileleri (Süper Zıplama, Süper Hız, Düşük Yerçekimi)** çok oyunculuda da çalışır
  - Oyun içindeyken de çalışan, tamamen **yeniden atanabilir (özelleştirilebilir) global kısayol tuşları**
  - Canlı telemetri (Oksijen, Batarya, Bayt), Her Zaman Üstte (*Always On Top*), sesli açma/kapama geri bildirimi, kalıcı ayarlar ve tek tıkla Steam'den oyun başlatma

> [!WARNING]
> **Çok Oyunculu (Client / Host Olmayan) Uyarısı:** **Süper Zıplama**, **Süper Hız** ve **Düşük Yerçekimi** özellikleri çok oyunculuda host olunmadığında da çalışır; ancak hasar hesaplaması host tarafında yapıldığı için **karakterinizin ölümüne sebep olabilir**. Ölme riskini göze alan kullanıcılar bu özellikleri çok oyunculu oturumlarda da kullanabilir.

---

## Varsayılan Kısayol Tuşları

Tüm kısayollar arayüz üzerinden tek tıkla başka bir tuşa yeniden atanabilir:

| Kısayol | Özellik | Mod |
|---|---|---|
| `F1` | Sınırsız Sağlık | Tek Oyunculu / Host |
| `F2` | Sınırsız Oksijen | Tek Oyunculu / Host |
| `F3` | Sınırsız Enerji | Tek Oyunculu / Host |
| `F4` | Düşme Hasarı Yok | Tek Oyunculu / Host |
| `F5` | Sınırsız Jetpack / İtici Yakıtı | Tek Oyunculu / Host |
| `F6` | Sınırsız Bayt | Tek Oyunculu / Host |
| `F7` | Hızlı Arazi Aracı | Tek Oyunculu & Çok Oyunculu |
| `F8` | Arazi Sertliğini Yoksay | Tek Oyunculu & Çok Oyunculu |
| `F9` | Hızlı Sırt Çantası Üretimi | Tek Oyunculu / Host |
| `F10` | Ücretsiz Sırt Çantası Üretimi | Tek Oyunculu / Host |
| `F11` | Ücretsiz & Hızlı Dünya Yazıcıları | Tek Oyunculu / Host |
| `Num 1` | Süper Zıplama | Tek Oyunculu & Çok Oyunculu ⚠️ *(Client: Ölüm Riski)* |
| `Num 2` | Süper Hız | Tek Oyunculu & Çok Oyunculu ⚠️ *(Client: Ölüm Riski)* |
| `Num 3` | Düşük Yerçekimi | Tek Oyunculu & Çok Oyunculu ⚠️ *(Client: Ölüm Riski)* |
| `Num 4` | Tracer Overlay Aç / Kapat | Tek Oyunculu & Çok Oyunculu |

---

## Gereksinimler

- **Windows 10 / 11 (64-bit)**
- **[.NET 10.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** *(hazır sürümü çalıştırmak için)*
- **Astroneer (Steam, 64-bit)**

---

## Kurulum ve Kullanım

### Hazır Sürümü Çalıştırma
1. Sağdaki **[Releases](../../releases)** bölümünden `AstroneerTrainer_v1.0.0_win-x64.zip` dosyasını indirin ve bir klasöre çıkarın.
2. **`AstroneerTrainer.exe`** dosyasını çalıştırın.
3. **Astroneer**'ı başlatın (veya uygulamadaki Steam başlatma butonunu kullanın); trainer oyuna otomatik olarak bağlanır.

### Kaynak Koddan Derleme
Bilgisayarınızda **.NET 10 SDK** kuruluysa projeyi doğrudan derleyebilirsiniz:

```powershell
git clone https://github.com/TheDarkGuardian/Astroneer-Trainer.git
cd Astroneer-Trainer
dotnet build -c Release
```

Derlenen dosyalar `bin\Release\net10.0-windows\` klasöründe oluşturulur.

---

## Proje Mimarisi

- `Engine/`
  - `UE4Reflection.cs` — Dinamik Unreal Engine 4 `GNames` / `GObjects` / `GWorld` yansıma çözümleyici
  - `AstroneerCheatEngine.cs` — Ana bellek motoru, telemetri okuyucu ve yetki (Host/Client) kontrolü
  - `GameThreadInvoker.cs` — Eşya ve kaynak oluşturma işlemleri için oyun iş parçacığı çağırıcı
  - `ItemTracker.cs` — Tracer Overlay için 3B→2B varlık ve konum izleyici
  - `CatalogData.cs` — Kaynak, gaz, eşya, makine ve araç sınıf kataloğu
  - `ProcessMemory.cs`, `NativeMethods.cs` — Win32 bellek erişimi ve yerel API tanımları
- `Overlay/` — Şeffaf WPF Tracer Overlay penceresi ve çizim katmanı (`TracerOverlayWindow`, `TracerCanvas`)
- `Services/` — Global kısayol dinleyici (`GlobalHotkeyService`) ve JSON ayar kalıcılığı (`SettingsService`)
- `ViewModels/` — MVVM durum yönetimi (`TrainerViewModel`)
- `Themes/` — Özel koyu tema (`WeModDarkTheme.xaml`)

---

## Sorumluluk Reddi

Bu araç yalnızca kişisel kullanım ve Unreal Engine 4 yansıma/bellek mimarisini inceleme amacıyla geliştirilmiştir. Host yetkisi gerektiren özellikler çok oyunculu istemci oturumlarında otomatik olarak sınırlandırılır; çok oyunculuda çalışan fizik özelliklerinin (Süper Zıplama, Süper Hız, Düşük Yerçekimi) kullanımı sırasında oluşabilecek karakter ölümü riski kullanıcıya aittir.

## Lisans

Bu proje **MIT Lisansı** altında dağıtılmaktadır. Ayrıntılar için [LICENSE](LICENSE) dosyasına bakın.

---

<a id="english"></a>

# Astro Wand — Astroneer Trainer (WPF / UE4)

> 🇹🇷 **Türkçe Dokümantasyon:** Türkçe anlatım için **[yukarıdaki Türkçe bölüme dönün ↑](#turkce)**.

A modern desktop trainer and transparent **Tracer Overlay (ESP)** for **Astroneer (Steam / UE4 x64)** built with C# and **.NET 10 WPF**, powered by **dynamic Unreal Engine 4 Reflection** *(UI language: Turkish)*.

[![License: MIT](https://img.shields.io/badge/License-MIT-amber.svg)](LICENSE)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20(x64)-blue)
![Framework](https://img.shields.io/badge/.NET-10.0%20WPF-purple)
![Game](https://img.shields.io/badge/Game-Astroneer%20(Steam%20UE4)-orange)

![Astro Wand — Astroneer Trainer](assets/preview.png)

---

## Key Features

- **🧭 Tracer Overlay (ESP & Pinned Waypoints — Singleplayer & Multiplayer)**
  - Click-through transparent WPF overlay anchored to the game window
  - 3D-to-2D tracking for Resources, Platforms, and Ruby objects with distance labels and toggleable tracer lines
  - Configurable scan distance (`25 m – 500 m`)
  - **Pin Current Location** custom waypoints with one-click clear (persisted across sessions)
- **❤️ Player (Singleplayer / Host)**
  - Unlimited Health, Unlimited Oxygen (+ Oxygen Use Multiplier `0.0x – 2.0x`), Unlimited Power
  - No Fall Damage, Unlimited Jetpack & Thruster Fuel
  - Unlimited Bytes & custom **Add Bytes** (`+500` – `+1,000,000`)
- **📦 Inventory & Spawner (Singleplayer / Host)**
  - **40+ Resources & Atmospheric Gases** (Raw, Refined, Composite, Hydrazine, Gases — `1–8` count)
  - **45+ Items, Terrain Augments, Machines & Vehicles** (QT-RTG, Hoverboard, VTOL, Large Rover, Large Shuttle, Silos, etc. — `1–5` count + **Spawn Packaged** toggle)
  - One-click Tether Bundle & Quick Spawn shortcuts
- **⛏️ Terrain & Crafting**
  - **Fast Terrain Tool** *(Singleplayer & Multiplayer)* (+ Dig Speed `1.0x – 10.0x`, Brush Size `0.5x – 3.0x`, Tool Range `1.0x – 2.5x`)
  - **Ignore Terrain Hardness** *(Singleplayer & Multiplayer)*
  - Fast Backpack Craft, Free Backpack Craft, and Free & Fast World Printers *(Singleplayer / Host)*
- **🚀 Physics & Game**
  - **Super Jump** (`1.0x – 4.0x`), **Super Speed** (Walk `1.0x – 5.0x` & Sprint `1.0x – 4.0x`), **Low Gravity** (`0.1x – 2.0x`) *(Singleplayer & Multiplayer — may cause character death when not host; see warning below)*
  - Adjustable Game Speed & Light Intensity multipliers with quick reset
- **⚙️ Smart Session Detection & QoL**
  - Automatically distinguishes **Singleplayer / Host (Authority)** from **Multiplayer Client** sessions — locking host-authoritative features (Health, Oxygen, Power, No Fall Damage, Bytes, Spawner, Crafting) while keeping **Tracer Overlay**, **Fast Terrain Tool**, **Ignore Terrain Hardness**, and **Physics cheats (Super Jump, Super Speed, Low Gravity)** usable in multiplayer
  - Fully **rebindable global hotkeys** that work in-game with optional audio feedback
  - Live telemetry (Oxygen, Battery, Bytes), Always On Top mode, persistent JSON settings, and one-click Steam game launch

> [!WARNING]
> **Multiplayer Client (Non-Host) Warning:** **Super Jump**, **Super Speed**, and **Low Gravity** work in multiplayer even when you are not the host; however, because damage is calculated on the host side, using them as a client **can cause your character to die** (fall/impact damage). Use them in multiplayer only if you are willing to take the risk of dying.

---

## Default Hotkeys

Every hotkey can be rebound directly from the trainer UI:

| Hotkey | Feature | Mode |
|---|---|---|
| `F1` | Unlimited Health | Singleplayer / Host |
| `F2` | Unlimited Oxygen | Singleplayer / Host |
| `F3` | Unlimited Power | Singleplayer / Host |
| `F4` | No Fall Damage | Singleplayer / Host |
| `F5` | Unlimited Jetpack / Thruster Fuel | Singleplayer / Host |
| `F6` | Unlimited Bytes | Singleplayer / Host |
| `F7` | Fast Terrain Tool | Singleplayer & Multiplayer |
| `F8` | Ignore Terrain Hardness | Singleplayer & Multiplayer |
| `F9` | Fast Backpack Craft | Singleplayer / Host |
| `F10` | Free Backpack Craft | Singleplayer / Host |
| `F11` | Free & Fast World Printers | Singleplayer / Host |
| `Num 1` | Super Jump | Singleplayer & Multiplayer ⚠️ *(Client: Death Risk)* |
| `Num 2` | Super Speed | Singleplayer & Multiplayer ⚠️ *(Client: Death Risk)* |
| `Num 3` | Low Gravity | Singleplayer & Multiplayer ⚠️ *(Client: Death Risk)* |
| `Num 4` | Toggle Tracer Overlay | Singleplayer & Multiplayer |

---

## Requirements

- **Windows 10 / 11 (64-bit)**
- **[.NET 10.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** *(to run prebuilt binaries)*
- **Astroneer (Steam, x64)**

---

## Installation & Usage

### Run Prebuilt Release
1. Download `AstroneerTrainer_v1.0.0_win-x64.zip` from **[Releases](../../releases)** and extract it.
2. Launch **`AstroneerTrainer.exe`**.
3. Start **Astroneer** (or click the Steam launch button inside the app); the trainer automatically attaches to the game process.

### Build from Source
Requires the **.NET 10 SDK**:

```powershell
git clone https://github.com/TheDarkGuardian/Astroneer-Trainer.git
cd Astroneer-Trainer
dotnet build -c Release
```

Output binaries are generated in `bin\Release\net10.0-windows\`.

---

## Project Architecture

- `Engine/`
  - `UE4Reflection.cs` — Dynamic Unreal Engine 4 `GNames` / `GObjects` / `GWorld` reflection resolver
  - `AstroneerCheatEngine.cs` — Core memory engine, telemetry loop, and Host/Client authority detection
  - `GameThreadInvoker.cs` — Game-thread invocation helper for item & resource spawning
  - `ItemTracker.cs` — 3D-to-2D entity and waypoint tracker for the Tracer Overlay
  - `CatalogData.cs` — Resource, gas, item, machine, and vehicle catalog
  - `ProcessMemory.cs`, `NativeMethods.cs` — Win32 memory access & native interop
- `Overlay/` — Transparent click-through WPF Tracer Overlay (`TracerOverlayWindow`, `TracerCanvas`)
- `Services/` — Global hotkey hook (`GlobalHotkeyService`) and JSON settings persistence (`SettingsService`)
- `ViewModels/` — MVVM state & commands (`TrainerViewModel`)
- `Themes/` — Custom dark WPF theme (`WeModDarkTheme.xaml`)

---

## Disclaimer

This software is intended for personal experimentation and educational exploration of Unreal Engine 4 reflection. Host-authoritative features are restricted in multiplayer client sessions; using client-compatible physics features (Super Jump, Super Speed, Low Gravity) in multiplayer carries a risk of character death at the user's own discretion.

## License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for details.
