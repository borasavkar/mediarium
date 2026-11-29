<p align="center"><img src="icon.jpg" width="200" alt="Mediarium"></p>

# Mediarium

Büyük video ve fotoğraf arşivleri için hızlı ve hafif bir Windows kütüphane uygulaması. Eski iTunes'taki gibi sanatçı, tür, grup, albüm, etiket ve puana göre gezinmeyi; küçük resimli ızgarayı ve tek tıkla kendi oynatıcınızda açmayı sağlar.

*A fast, lightweight Windows library manager for large video and photo collections: browse by artist/person, genre, group, album, tag and rating, with a thumbnail grid and one-click playback in your own player.*

## İndirme

[**Son sürümü indirin**](https://github.com/borasavkar/mediarium/releases/latest): `Mediarium.exe` dosyasını indirip çalıştırın. Kurulum gerektirmez, .NET de gerekmez (Windows 10/11, 64 bit). Exe dijital olarak imzalı olmadığı için Windows SmartScreen ilk açılışta uyarı gösterebilir: "Ek bilgi" → "Yine de çalıştır".

*[Download the latest release](https://github.com/borasavkar/mediarium/releases/latest) and run `Mediarium.exe`. No installation or .NET needed.*

## Özellikler

- **Hızlı:** On binlerce video belleğe alınır; filtreleme ve arama anında sonuç verir. Liste ve ızgara yalnızca ekranda görünen öğeleri çizer. Sıralama Windows Gezgini gibidir (2, 10'dan önce gelir).
- **Video ve fotoğraf klasörleri ayrı:** Bir klasörü video klasörü ya da fotoğraf klasörü olarak eklersiniz; video klasöründen yalnızca videolar, fotoğraf klasöründen yalnızca fotoğraflar gelir. Aynı klasör ikisi birden olabilir. Üstteki "Video | Fotoğraf | Hepsi" seçimiyle geçiş yapılır.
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
- **Küçük resimler:** Videolarda FFmpeg ile, fotoğraflarda Windows'un kendi resim çözücüsüyle arka planda üretilir; telefonla dik çekilmiş fotoğraflar doğru yönde gösterilir. Ekranda görünenler öne alınır.
- **Kapak resimleri:** Video klasöründeki `front`, `cover`, `folder`, `poster`, `back` adlı resimler fotoğraf sayılmaz; o klasördeki videonun kapağı olarak gösterilir.
- **Fotoğraflar:** Çekim tarihi ve makine bilgisi okunur (sütun ve sıralama olarak da); seçilen fotoğraf sağ panelde büyük gösterilir; ayrı bir fotoğraf görüntüleyici seçilebilir.
- **Düzenleme ve dosya bilgileri:**
  - Tek ya da çok sayıda videonun başlığını, sanatçısını, türünü, grubunu, albümünü ve etiketlerini değiştirebilirsiniz.
  - Değişiklikler dosyaya da yazılır (Ayarlar'dan kapatılabilir): MP4, M4V, MOV ve WMV'de Windows'un kendi yöntemiyle (Gezgin'de Özellikler > Ayrıntılar'da görünür), MKV'de [MKVToolNix](https://mkvtoolnix.download/) kuruluysa dosyanın kendi etiket alanına. MKV'ye yazdıktan sonra sonuç dosyadan yeniden okunup doğrulanır.
  - JPEG fotoğraflarda puan ve etiketler Windows'un yöntemiyle; fotoğraftaki kişiler üç standarda birden yazılır: Microsoft (Gezgin'de "Kişiler"), MWG yüz bölgeleri ve IPTC "Person In Image". Kişiler ve albüm ayrıca etiket olarak da yazılır (Apple Fotoğraflar gibi yalnızca etiket okuyan programlar için). Görüntü yeniden sıkıştırılmaz: yazmadan sonra pikseller orijinalle karşılaştırılır, en küçük fark varsa orijinale dokunulmaz.
- **Dosya işlemleri (sağ tık menüsü):** Oynat, klasörde göster, yeniden adlandır (o videoyu gösteren kısayollar da güncellenir), Windows özellikleri, sil. Silinen videolar **Geri Dönüşüm Kutusu'na** taşınır; puan ve etiketleri uygulamada saklanır, geri yüklenince geri gelir.
- **Klasör izleme:** Uygulama açıkken klasöre eklenen, silinen ya da adı değişen videolar birkaç saniye içinde listeye yansır. Gezgin'de adı değişen video tanınır ve bilgilerini korur.
- **Oynatma:** Çift tıklayın ya da Enter'a basın. Video Windows'un varsayılan programında ya da Ayarlar'da seçtiğiniz oynatıcıda (örneğin VLC) açılır.
- Uygulamanın kendi bilgileri `%LocalAppData%\Mediarium` klasöründeki veritabanında tutulur.

## Yol haritası

1. ✅ Videolar, mevcut düzenin içeri alınması, filtreleme, oynatma (v0.1)
2. ✅ Dosyaya bilgi yazma ve dosyadan okuma, yeniden adlandırma, silme, klasör izleme (v0.2)
3. ✅ Albüm alanı (v0.3), fotoğraf desteği (v0.4)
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
