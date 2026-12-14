# Monster Control

Monster (Clevo tabanlı) laptoplar için Clevo Control Center'ın yerine geçen hafif, Türkçe kontrol programı.

> **Resmî değildir.** Monster Notebook veya Clevo ile bağlantısı yoktur. Program donanıma (EC/BIOS) doğrudan komut gönderir; kullanım sorumluluğu size aittir. Sorun yaşarsanız Clevo Control Center ile fabrika ayarlarına dönebilirsiniz.

## Özellikler

- **Fan:** canlı sıcaklık ve RPM; Sessiz / Otomatik / Özel eğri / Maksimum modları; sürükle-bırak fan eğrisi; hız takviyesi; ısı koruması (95°C'de geçici Maksimum)
- **Güç modu:** Sessiz, Güç tasarrufu, Eğlence, Performans
- **Klavye ışığı:** renk, parlaklık, uyku zamanlayıcısı ve 20 efekt; müzik, bas ve spektrum efektleri hoparlör çıkışına tepki verir.
- **Otomasyon:** oyun/program profilleri, pilde tasarruf, gece modu, klavye bildirim ışıkları
- **Sistem:** son 24 saatin sıcaklık grafiği, pil sağlığı, fan temizleme, ekran yenileme hızı, Windows tuşu kilidi, dokunmatik yüzey
- Sistem tepsisi (CPU sıcaklığı simgede), Ctrl+Shift+F kısayolu, Windows ile başlatma

## Ekran görüntüleri

Klavye ışığı sayfasında parlaklığı, uyku zamanlayıcısını, rengi ve efektleri tek yerden ayarlayabilirsin.

![Klavye ışığı, parlaklık, efektler ve renk seçenekleri](docs/screenshots/keyboard-overview.png)

Bas ve müzik efektleri hoparlörden gelen sesi izleyerek klavyede ritim ve tonlara göre ışık üretir. Mikrofon kullanılmaz. Hız ayarı efektlerin tepkisini değiştirir.

![Klavye efektleri: bas, müzik, spektrum ve diğer seçenekler](docs/screenshots/keyboard-effects.png)

## Gereksinimler

- Windows 10/11, x64
- Laptopta **Clevo Control Center sürücülerinin kurulu olması** (Monster laptoplarda fabrikadan gelir). Program Clevo'nun `InsydeDCHU.dll` dosyasını kendi pakete koymaz; bilgisayarınızdaki Clevo kurulumundan kullanır.

## Uyumluluk

| Model | Durum |
|---|---|
| Monster Abra A5 V17.2 | Test edildi |
| Diğer Clevo tabanlı Monster modelleri | Test edilmedi: program açılışta uyarır, onay vermeden hiçbir ayarı değiştirmez ("Sadece izle" modu var) |

Kendi modelinizde denediyseniz sonucu bildirin; test edilmiş listeye eklenebilir.

## Kurulum

`MonsterControl.exe`'yi indirip çalıştırın. Kurulum ve .NET gerekmez. Ayarlar `%AppData%\MonsterFan` klasöründe tutulur.

## Derleme

.NET 8 SDK ile:

```
yayinla.bat
```

Çıktı: `yayin\MonsterControl.exe`.
