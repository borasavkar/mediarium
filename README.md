<p align="center"><img src="icon.jpg" width="200" alt="Mediarium"></p>

# Mediarium

Büyük video arşivleri için hızlı ve hafif bir Windows kütüphane uygulaması. Eski iTunes'taki gibi sanatçı, tür, grup, etiket ve puana göre gezinmeyi; küçük resimli ızgarayı ve tek tıkla kendi oynatıcınızda açmayı sağlar.

*A fast, lightweight Windows library manager for large video collections: browse by artist, genre, group, tag and rating, with a thumbnail grid and one-click playback in your own player.*

## İndirme

[**Son sürümü indirin**](https://github.com/borasavkar/mediarium/releases/latest): `Mediarium.exe` dosyasını indirip çalıştırın. Kurulum gerektirmez, .NET de gerekmez (Windows 10/11, 64 bit). Exe dijital olarak imzalı olmadığı için Windows SmartScreen ilk açılışta uyarı gösterebilir: "Ek bilgi" → "Yine de çalıştır".

*[Download the latest release](https://github.com/borasavkar/mediarium/releases/latest) and run `Mediarium.exe`. No installation or .NET needed.*

## Özellikler (v0.1)

- **Hızlı:** On binlerce video belleğe alınır; filtreleme ve arama anında sonuç verir. Liste ve ızgara yalnızca ekranda görünen öğeleri çizer.
- **Mevcut düzeni içeri alır:**
  - Klasör adları sanatçı, tür, grup ya da etiket olur.
  - Dosya adındaki `(4stars)` gibi ifadeler puana dönüşür.
  - `(5stars)` gibi puan klasörleri de puan olarak okunur.
  - Windows kısayolları (`.lnk`) videonun ek klasörleri sayılır.
- **Klasörlerin anlamını siz belirlersiniz:** Klasör listesinde sağ tıklayıp "Sanatçı / Tür / Grup / Etiket / Yok say" seçeneklerinden birini seçersiniz. Bütün videolar anında güncellenir.
- **iTunes tarzı gezinme:**
  - Listelerde Ctrl ile birden fazla değer seçilebilir.
  - Her listedeki sayılar diğer filtrelere göre güncellenir.
  - Puan filtresi ve sıralama seçenekleri vardır.
- **Küçük resimler:** FFmpeg ile arka planda üretilir. Ekranda görünen videolar öne alınır.
- **Düzenleme:**
  - Tek videonun ya da birden fazla seçili videonun başlığını, sanatçısını, türünü, grubunu ve etiketlerini değiştirebilirsiniz.
  - Puan vermek için 1–5 tuşlarını, puanı silmek için 0 tuşunu kullanın.
- **Oynatma:** Çift tıklayın ya da Enter'a basın. Video Windows'un varsayılan programında ya da Ayarlar'da seçtiğiniz oynatıcıda (örneğin VLC) açılır.
- **Güvenli:** Bu sürüm video dosyalarınızı **değiştirmez, taşımaz, silmez**; yalnızca okur. Bilgiler `%LocalAppData%\Mediarium` klasöründeki veritabanında tutulur.

## Yol haritası

1. ✅ Videolar, mevcut düzenin içeri alınması, filtreleme, oynatma
2. ⏳ Fotoğraf desteği (aynı kütüphanede "Video / Fotoğraf" seçimi)
3. ⏳ Bilgileri dosyanın içine yazma (MP4 ve MKV) ve iTunes gibi klasörleri otomatik düzenleme (önizlemeli ve geri alınabilir)

## Gereksinimler

- Windows 10 veya 11
- Küçük resimler için [FFmpeg](https://ffmpeg.org/). `ffmpeg.exe` ve `ffprobe.exe` PATH'te olmalı ya da Ayarlar'dan klasörleri seçilmeli.

## Derleme

```powershell
dotnet build src/Mediarium -c Release
```

Kurulum gerektirmeyen tek bir exe üretmek için:

```powershell
dotnet publish src/Mediarium -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## Lisans

[MIT](LICENSE)
