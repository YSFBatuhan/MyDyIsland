# MyDyIsland

[English](README.md)

Windows masaüstünün üstünde duran küçük bir ada. Saati, çalan şarkıyı ya da çalışan zamanlayıcıyı gösterir. Fareyi üstüne getirince açılır; içinde not, takvim, müzik düğmeleri ve birkaç araç daha vardır.

![Adanın kullanımı](docs/tanitim.gif)

*Görünen şarkı, toplantılar ve süreler örnektir.*

## Neler yapar

- Yazdığını Obsidian'daki bugünün notuna ya da seçtiğin klasöre kaydeder. Görev ve başlık da eklenir.
- `yarın 9'da spor` gibi cümlelerden hatırlatma kurar.
- Zamanlayıcı ve Pomodoro çalıştırır.
- Google ve Outlook takvimlerini tek ay görünümünde birleştirir.
- Çalan müziği yönetir.
- Ekran görüntüsü ve video alır, bunları uygulamaya ya da oyuna göre klasörlere ayırır.
- Dosyalarını bekletir ya da QR kodla telefonuna gönderir.
- Android telefonunun ekranını kabloyla ya da Wi-Fi'dan masaüstünde açar. Bunun için [scrcpy](https://github.com/Genymobile/scrcpy) kullanır.
- Bugün hangi uygulamada ne kadar kaldığını gösterir.

Ada havada durabilir ya da üst kenara yapışabilir. Koyu, beyaz, cam ve düz görünümleri var.

## Kurulum

[Releases](https://github.com/YSFBatuhan/MyDyIsland/releases) sayfasından zip'i indir, aç ve `MyDyIsland.exe` dosyasını çalıştır. 64 bit Windows 10 (1809 ve sonrası) ya da Windows 11 gerekir. Başka bir şey kurman gerekmez.

Program imzalı olmadığı için Windows ilk açılışta uyarabilir. İstersen kendin derleyebilirsin.

| Kısayol | |
| --- | --- |
| `Ctrl+Alt+D` | Adayı açar ya da kapatır |
| `Ctrl+Alt+F6` | Mikrofonu kapatır ya da açar |
| `Ctrl+Alt+F7` | Ekran görüntüsü alır |
| `Ctrl+Alt+F8` | Kaydı başlatır ya da bitirir |

Bu erken bir sürüm, şimdiye kadar çok az bilgisayarda denendi. Bozuk bir şey görürsen issue aç.

## Gizlilik

Hesap ve takip yok. Program iki şey için internete çıkar: bağladığın takvimleri okumak ve telefon ekranını istersen scrcpy'yi indirmek. Telefona dosya gönderme kendi ağında kalır ama düz HTTP kullanır, bu yüzden güvendiğin Wi-Fi'da kullan.

Takvim adresleri şifreli saklanır. Uygulama süreleri bilgisayarında durur ve yedi gün sonra silinir.

Telefon ekranı için telefonda USB ya da kablosuz hata ayıklama açık olmalı. İşin bitince kapat, çünkü izin verdiğin bilgisayar telefonu yönetebilir.

## Derleme

[.NET 10 SDK](https://dotnet.microsoft.com/download) ile:

```
dotnet test Tests
dotnet publish App -c Release -o yayin
```

`Core` kuralları içerir ve Windows'a bağlı değildir. `App` WPF penceresidir.

## Lisans

[MIT](LICENSE). Kullanılan kitaplıklar [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) dosyasında. Apple, Google, Microsoft ve Obsidian ile bağlantısı yoktur.
