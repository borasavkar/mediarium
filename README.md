<p align="center"><img src="icon.jpg" width="200" alt="Mediarium"></p>

# Mediarium

Büyük video, fotoğraf ve müzik arşivleri için hızlı ve hafif bir Windows kütüphane uygulaması. Eski iTunes'taki gibi sanatçı, tür, grup, albüm, etiket ve puana göre gezinmeyi; küçük resimli ızgarayı, tek tıkla kendi oynatıcınızda açmayı ve dosyaları bilgilerine göre klasörlere düzenlemeyi sağlar.

*A fast, lightweight Windows library manager for large video, photo and music collections: browse by artist/person, genre, group, album, tag and rating, with a thumbnail grid, one-click playback in your own player and iTunes-style folder organizing.*

## İndirme

[**Son sürümü indirin**](https://github.com/borasavkar/mediarium/releases/latest): `Mediarium.exe` dosyasını indirip çalıştırın. Kurulum gerektirmez, .NET de gerekmez (Windows 10/11, 64 bit). Exe dijital olarak imzalı olmadığı için Windows SmartScreen ilk açılışta uyarı gösterebilir: "Ek bilgi" → "Yine de çalıştır".

*[Download the latest release](https://github.com/borasavkar/mediarium/releases/latest) and run `Mediarium.exe`. No installation or .NET needed.*

## Özellikler

- **Hızlı:** On binlerce video belleğe alınır; filtreleme ve arama anında sonuç verir. Liste ve ızgara yalnızca ekranda görünen öğeleri çizer. Sıralama Windows Gezgini gibidir (2, 10'dan önce gelir).
- **Video, fotoğraf ve müzik klasörleri ayrı:** Bir klasörü video, fotoğraf ya da müzik klasörü olarak eklersiniz; her klasörden yalnızca o türdeki dosyalar gelir. Aynı klasör birden fazla tür olabilir. Üstteki "Video | Fotoğraf | Müzik | Hepsi" seçimiyle geçiş yapılır.
- **Mevcut düzeni içeri alır:**
  - Klasör adları sanatçı, tür, grup ya da etiket olur.
  - Dosya adındaki `(4stars)` gibi ifadeler ve `(5stars)` gibi puan klasörleri puana dönüşür.
  - Windows kısayolları (`.lnk`) videonun ek klasörleri sayılır.
  - Dosyaların içinde önceden olan sanatçı, tür, albüm, etiket, yayımcı ve puan bilgileri okunur. Dönüştürücü program adları gibi anlamsız değerler atlanır; istemediğiniz bir değeri listede sağ tıklayarak gizleyebilirsiniz. Dosyadaki başlık kullanılmaz.
- **Klasörlerin anlamını siz belirlersiniz:** Klasör listesinde sağ tıklayıp "Sanatçı / Tür / Grup / Albüm / Etiket / Yok say" seçeneklerinden birini seçersiniz.
- **iTunes tarzı gezinme ve puanlama:**
  - Listelerde Ctrl ile birden fazla değer seçilebilir; sayılar diğer filtrelere göre güncellenir.
  - Her listenin başındaki "(Sanatçısı olmayan)", "(Albümü olmayan)" gibi satırlar bilgisi eksik dosyaları bulmayı kolaylaştırır.
  - Puan sütununda silik yıldızlar görünür; fareyle üzerine gelince vereceğiniz puan yanar, tıklayınca kaydedilir. 1–5 ve 0 tuşları da çalışır.
  - Liste görünümünde sütun başlığına tıklayarak sıralama.
- **Küçük resimler:** Videolarda FFmpeg ile, fotoğraflarda Windows'un kendi resim çözücüsüyle arka planda üretilir; telefonla dik çekilmiş fotoğraflar doğru yönde gösterilir. Ekranda görünenler öne alınır.
- **Kapak resimleri:** Video klasöründeki `front`, `cover`, `folder`, `poster`, `back` adlı resimler fotoğraf sayılmaz; o klasördeki videonun kapağı olarak gösterilir.
- **Fotoğraflar:** Çekim tarihi ve makine bilgisi okunur (sütun ve sıralama olarak da); seçilen fotoğraf sağ panelde büyük gösterilir; ayrı bir fotoğraf görüntüleyici seçilebilir.
- **Müzik:** MP3, M4A, FLAC, WAV, OGG, Opus, WMA, AAC, AIFF ve benzeri dosyalar. Sanatçı, albüm, başlık, parça numarası ve yıl dosyanın içinden okunur; şarkının içindeki kapak resmi ya da klasördeki `folder.jpg` / `cover.jpg` gösterilir. Parça ve yıl sütunları; albüme göre sıralamada parça sırası korunur. Ayrı bir müzik çalar seçilebilir; çalar seçilmemişse birden fazla şarkı bir çalma listesi olarak açılır.
- **Klasörleri iTunes gibi düzenleme:** "Düzenle…" penceresi, dosyaların bilgilerine göre gideceği yeri önce önizleme olarak gösterir; onaylarsanız taşır. Şablonlar türe göre ayrıdır ve değiştirilebilir (varsayılanlar: video `{Sanatçı}\{Albüm}\{Başlık}`, fotoğraf `{Yıl}\{Albüm}\{Dosya}`, müzik `{Sanatçı}\{Albüm}\{Parça} {Başlık}`). Altyazı, .nfo ve şarkı sözü dosyaları kendi dosyasıyla birlikte, kapak resimleri, klasördeki dosyalar hep birlikte aynı yere gidiyorsa onlarla taşınır; kısayollar güncellenir; hiçbir dosyanın üzerine yazılmaz. "Son düzenlemeyi geri al" ile her şey eski yerine döner. Bilgileri kaydettiğinizde dosyanın yeri değişecekse uygulama taşımak isteyip istemediğinizi sorar.
- **Düzenleme ve dosya bilgileri:**
  - Tek ya da çok sayıda dosyanın başlığını, sanatçısını, türünü, grubunu, albümünü ve etiketlerini değiştirebilirsiniz. Seçili dosyalarda değerler farklıysa alan "(çeşitli)" görünür; kutuya tıklayınca hangi değerin kaç dosyada olduğu listelenir.
  - Yazarken kutunun altında o alanda daha önce kullanılmış değerler önerilir; ▾ düğmesi (ya da F4) bütün listeyi açar, tıklanan değer kutuya eklenir ya da çıkarılır. Listede olmayan değerler de serbestçe yazılabilir.
  - **Yıl** kutusu: şarkılarda dosyadaki yıl, fotoğraflarda çekim yılı hazır gelir, değiştirilebilir. Kutu boşsa klasör düzenlemede yıl klasörü yapılmaz. Şarkılarda yıl dosyaya da yazılır.
  - Değişiklikler dosyaya da yazılır (Ayarlar'dan kapatılabilir): MP4, M4V, MOV, WMV ile MP3, M4A, FLAC ve WMA'da Windows'un kendi yöntemiyle (Gezgin'de Özellikler > Ayrıntılar'da görünür; MP3'te etiketlerin, FLAC'ta puan ve etiketlerin yeri yoktur). MKV'de dosyanın kendi etiket alanına, uygulamanın içinde gelen [MKVToolNix](https://mkvtoolnix.download/) parçalarıyla yazılır; MKVToolNix kuruluysa o kullanılır. MKV'ye yazdıktan sonra sonuç dosyadan yeniden okunup doğrulanır.
  - Windows Gezgini MKV dosyalarının puanını kendiliğinden göstermez; ücretsiz [Icaros](https://github.com/Xanashi/Icaros) eklentisi kuruluysa gösterir (Gezgin'den değiştirilemez). Ayarlar'da Icaros'un kurulu olup olmadığı görünür.
  - JPEG fotoğraflarda puan ve etiketler Windows'un yöntemiyle; fotoğraftaki kişiler üç standarda birden yazılır: Microsoft (Gezgin'de "Kişiler"), MWG yüz bölgeleri ve IPTC "Person In Image". Kişiler ve albüm ayrıca etiket olarak da yazılır (Apple Fotoğraflar gibi yalnızca etiket okuyan programlar için). Görüntü yeniden sıkıştırılmaz: yazmadan sonra pikseller orijinalle karşılaştırılır, en küçük fark varsa orijinale dokunulmaz.
- **Dosya işlemleri (sağ tık menüsü):** Oynat, klasörde göster (Gezgin dosya seçili olarak açılır), yeniden adlandır (o videoyu gösteren kısayollar da güncellenir), Windows özellikleri, sil. Silinen videolar **Geri Dönüşüm Kutusu'na** taşınır; puan ve etiketleri uygulamada saklanır, geri yüklenince geri gelir.
- **Klasör izleme:** Uygulama açıkken klasöre eklenen, silinen ya da adı değişen videolar birkaç saniye içinde listeye yansır. Gezgin'de adı değişen video tanınır ve bilgilerini korur.
- **Oynatma:** Çift tıklayın ya da Enter'a basın. Video Windows'un varsayılan programında ya da Ayarlar'da seçtiğiniz oynatıcıda (örneğin VLC) açılır.
- Uygulamanın kendi bilgileri `%LocalAppData%\Mediarium` klasöründeki veritabanında tutulur.

## Yol haritası

1. ✅ Videolar, mevcut düzenin içeri alınması, filtreleme, oynatma (v0.1)
2. ✅ Dosyaya bilgi yazma ve dosyadan okuma, yeniden adlandırma, silme, klasör izleme (v0.2)
3. ✅ Albüm alanı (v0.3), fotoğraf desteği (v0.4)
4. ✅ iTunes gibi klasörleri düzenleme (önizlemeli ve geri alınabilir), müzik desteği (v0.5)

## Gereksinimler

- Windows 10 veya 11
- Küçük resimler ve MKV bilgilerini okumak için [FFmpeg](https://ffmpeg.org/). `ffmpeg.exe` ve `ffprobe.exe` PATH'te olmalı ya da Ayarlar'dan klasörleri seçilmeli.
- MKV dosyalarına bilgi yazmak için gereken MKVToolNix parçaları uygulamanın içinde gelir; ayrıca kurmak gerekmez.

## Derleme

```powershell
dotnet build src/Mediarium -c Release
```

Kurulum gerektirmeyen tek bir exe üretmek için (derleme sırasında `mkvextract.exe` ve `mkvpropedit.exe` exe'nin içine konur; varsayılan olarak Scoop'un MKVToolNix klasöründen alınır, başka bir klasör için `-p:MkvToolNixDir=...` verin; bulunamazsa uygulama onlarsız derlenir ve kurulu MKVToolNix'i kullanır):

```powershell
dotnet publish src/Mediarium -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

## Lisans

Mediarium: [MIT](LICENSE)

### Üçüncü taraf yazılımlar / Third-party software

Yayımlanan `Mediarium.exe`, [MKVToolNix](https://mkvtoolnix.download/) programının değiştirilmemiş `mkvextract.exe` ve `mkvpropedit.exe` dosyalarını içerir (Moritz Bunkus, GNU GPL v2). Uygulama bunları ilk kullanımda `%LocalAppData%\Mediarium\tools` klasörüne, lisans metniyle birlikte çıkarır. Lisans: [src/Mediarium/Tools/MKVToolNix/COPYING.txt](src/Mediarium/Tools/MKVToolNix/COPYING.txt) · Kaynak kodu: <https://mkvtoolnix.download/source.html>

*The released `Mediarium.exe` contains unmodified `mkvextract.exe` and `mkvpropedit.exe` from MKVToolNix by Moritz Bunkus, licensed under the GNU GPL v2. Source code: <https://mkvtoolnix.download/source.html>*
