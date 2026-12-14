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

Görüntüler uygulamanın ana bölümlerini gösterir. Kartları açarak ilgili ekranı ve kısa açıklamasını görebilirsin.

<details>
<summary>Fan — sıcaklık, devir ve fan eğrisi</summary>

İşlemci ve ekran kartı sıcaklıklarını ve fan hızlarını izle; sessiz, otomatik, özel eğri veya maksimum modunu seç.

![Fan kontrol ekranı](docs/screenshots/fan.png)
</details>

<details>
<summary>Güç modu — performans profilleri</summary>

Güç tasarrufu, sessiz, eğlence ve performans profillerini; Windows güç planını ve işlemci turbo davranışını ayarla.

![Güç modu ekranı](docs/screenshots/power.png)
</details>

<details>
<summary>Klavye ışığı — renk ve efektler</summary>

Parlaklığı, uyku zamanlayıcısını, renkleri ve efekt hızını seç. Bas ve müzik efektleri hoparlör çıkışını izleyip ritme ve tona göre ışık üretir; mikrofon kullanmaz.

![Klavye ışığı ekranı](docs/screenshots/keyboard-overview.png)

![Bas, müzik ve diğer efektlerin yakın görünümü](docs/screenshots/keyboard-effects.png)
</details>

<details>
<summary>Otomasyon — program, pil ve gece kuralları</summary>

Program profilleriyle uygulama açılıp kapanınca ayarları değiştir; pil, gece ve klavye bildirim ışığı kurallarını yönet.

![Otomasyon ekranı](docs/screenshots/automation.png)
</details>

<details>
<summary>İzleyici — canlı sistem kullanımı</summary>

İşlemci, bellek, ekran kartı, disk ve ağ kullanımını grafiklerle izle.

![Sistem izleyicisi ekranı](docs/screenshots/monitor.png)
</details>

<details>
<summary>Araçlar — oyun modu ve başlangıç uygulamaları</summary>

Oyun modunu aç, bellek temizleyiciyi çalıştır ve Windows başlangıç uygulamalarını yönet.

![Araçlar ekranı](docs/screenshots/tools.png)
</details>

<details>
<summary>Makrolar — kişisel kısayollar</summary>

Kısayol tuşlarına güç veya fan modu, oyun modu ve klavye ışığı gibi eylemler ata.

![Makrolar ekranı](docs/screenshots/macros.png)
</details>

<details>
<summary>Stres testi — sıcaklık karşılaştırması</summary>

Kısa testler çalıştırıp sıcaklık ve performans sonuçlarını karşılaştır.

![Stres testi ekranı](docs/screenshots/stress-test.png)
</details>

<details>
<summary>Sistem — sıcaklık geçmişi ve aygıt araçları</summary>

Son 24 saatin sıcaklık geçmişini, pil durumunu, fan temizleme aracını, ses seviyesini ve aygıt seçeneklerini görüntüle.

![Sistem ekranı](docs/screenshots/system.png)
</details>

<details>
<summary>Ekranlar — monitör ayarları</summary>

Bağlı ekranların yenileme hızını ve parlaklığını, ayrıca ekran renk ayarlarını değiştir.

![Ekranlar sayfası](docs/screenshots/displays.png)
</details>

<details>
<summary>Ayarlar — başlangıç, koruma ve cihaz bilgisi</summary>

Windows ile başlatma, ısı koruması, tepsi sıcaklığı ve kısayol seçeneklerini ayarla. Görüntüdeki seri numarası gizlenmiştir.

![Ayarlar ekranı](docs/screenshots/settings.png)
</details>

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
