<p align="center"><img src="icon.jpg" width="200" alt="Mediarium"></p>

# Mediarium

Büyük video arşivleri için hızlı ve hafif bir Windows kütüphane uygulaması. Eski iTunes'taki gibi sanatçı, tür, grup, albüm, etiket ve puana göre gezinmeyi; küçük resimli ızgarayı ve tek tıkla kendi oynatıcınızda açmayı sağlar.

*A fast, lightweight Windows library manager for large video collections: browse by artist, genre, group, tag and rating, with a thumbnail grid and one-click playback in your own player.*

## İndirme

[**Son sürümü indirin**](https://github.com/borasavkar/mediarium/releases/latest): `Mediarium.exe` dosyasını indirip çalıştırın. Kurulum gerektirmez, .NET de gerekmez (Windows 10/11, 64 bit). Exe dijital olarak imzalı olmadığı için Windows SmartScreen ilk açılışta uyarı gösterebilir: "Ek bilgi" → "Yine de çalıştır".

*[Download the latest release](https://github.com/borasavkar/mediarium/releases/latest) and run `Mediarium.exe`. No installation or .NET needed.*

## Özellikler

- **Hızlı:** On binlerce video belleğe alınır; filtreleme ve arama anında sonuç verir. Liste ve ızgara yalnızca ekranda görünen öğeleri çizer. Sıralama Windows Gezgini gibidir (2, 10'dan önce gelir).
- **Mevcut düzeni içeri alır:**
  - Klasör adları sanatçı, tür, grup ya da etiket olur.
  - Dosya adındaki `(4stars)` gibi ifadeler ve `(5stars)` gibi puan klasörleri puana dönüşür.
  - Windows kısayolları (`.lnk`) videonun ek klasörleri sayılır.
  - Dosyaların içinde önceden olan sanatçı, tür, albüm, etiket, yayımcı ve puan bilgileri okunur. Dönüştürücü program adları gibi anlamsız değerler atlanır; istemediğiniz bir değeri listede sağ tıklayarak gizleyebilirsiniz. Dosyadaki başlık kullanılmaz.
- **Klasörlerin anlamını siz belirlersiniz:** Klasör listesinde sağ tıklayıp "Sanatçı / Tür / Grup / Albüm / Etiket / Yok say" seçeneklerinden birini seçersiniz.
- **iTunes tarzı gezinme ve puanlama:**
  - Listelerde Ctrl ile birden fazla değer seçilebilir; sayılar diğer filtrelere göre güncellenir.
  - Puan sütununda silik yıldızlar görünür; fareyle üzerine gelince vereceğiniz puan yanar, tıklayınca kaydedilir. 1–5 ve 0 tuşları da çalışır.
  - Liste görünümünde sütun başlığına tıklayarak sıralama.
- **Küçük resimler:** FFmpeg ile arka planda üretilir. Ekranda görünen videolar öne alınır.
- **Düzenleme ve dosya bilgileri:**
  - Tek ya da çok sayıda videonun başlığını, sanatçısını, türünü, grubunu, albümünü ve etiketlerini değiştirebilirsiniz.
  - Değişiklikler dosyaya da yazılır (Ayarlar'dan kapatılabilir): MP4, M4V, MOV ve WMV'de Windows'un kendi yöntemiyle (Gezgin'de Özellikler > Ayrıntılar'da görünür), MKV'de [MKVToolNix](https://mkvtoolnix.download/) kuruluysa dosyanın kendi etiket alanına. MKV'ye yazdıktan sonra sonuç dosyadan yeniden okunup doğrulanır.
- **Dosya işlemleri (sağ tık menüsü):** Oynat, klasörde göster, yeniden adlandır (o videoyu gösteren kısayollar da güncellenir), Windows özellikleri, sil. Silinen videolar **Geri Dönüşüm Kutusu'na** taşınır; puan ve etiketleri uygulamada saklanır, geri yüklenince geri gelir.
- **Klasör izleme:** Uygulama açıkken klasöre eklenen, silinen ya da adı değişen videolar birkaç saniye içinde listeye yansır. Gezgin'de adı değişen video tanınır ve bilgilerini korur.
- **Oynatma:** Çift tıklayın ya da Enter'a basın. Video Windows'un varsayılan programında ya da Ayarlar'da seçtiğiniz oynatıcıda (örneğin VLC) açılır.
- Uygulamanın kendi bilgileri `%LocalAppData%\Mediarium` klasöründeki veritabanında tutulur.

## Yol haritası

1. ✅ Videolar, mevcut düzenin içeri alınması, filtreleme, oynatma (v0.1)
2. ✅ Dosyaya bilgi yazma ve dosyadan okuma, yeniden adlandırma, silme, klasör izleme (v0.2)
3. ⏳ Fotoğraf desteği (aynı kütüphanede "Video / Fotoğraf" seçimi)
4. ⏳ iTunes gibi klasörleri otomatik düzenleme (önizlemeli ve geri alınabilir)

## Gereksinimler

- Windows 10 veya 11
- Küçük resimler ve MKV bilgilerini okumak için [FFmpeg](https://ffmpeg.org/). `ffmpeg.exe` ve `ffprobe.exe` PATH'te olmalı ya da Ayarlar'dan klasörleri seçilmeli.
- MKV dosyalarına bilgi yazmak için (isteğe bağlı) [MKVToolNix](https://mkvtoolnix.download/).

## Derleme

```powershell
dotnet build src/Mediarium -c Release
```

Kurulum gerektirmeyen tek bir exe üretmek için:

```powershell
dotnet publish src/Mediarium -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

## Lisans

[MIT](LICENSE)
