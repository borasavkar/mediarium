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
- **Listeler türlere göre ayrı:** Videoların sanatçıları, fotoğraflardaki kişiler ve müzik sanatçıları birbirine karışmaz; tür, grup, albüm ve etiketler de öyle. Her sekmenin kendi seçimi vardır. "Hepsi" sekmesinde aynı ad her tür için ayrı satırdadır. Bir klasör adına verdiğiniz anlam (sanatçı, grup…) yalnızca baktığınız tür için geçerlidir. Yüz tanıma yalnızca fotoğraf klasörlerindeki resimlere bakar.
- **Mevcut düzeni içeri alır:**
  - Klasör adları sanatçı, tür, grup ya da etiket olur.
  - Dosya adındaki `(4stars)` gibi ifadeler ve `(5stars)` gibi puan klasörleri puana dönüşür.
  - Windows kısayolları (`.lnk`) videonun ek klasörleri sayılır.
  - Dosyaların içinde önceden olan sanatçı, tür, albüm, etiket, yayımcı ve puan bilgileri okunur. Dönüştürücü program adları gibi anlamsız değerler atlanır; istemediğiniz bir değeri listede sağ tıklayarak gizleyebilirsiniz. Dosyadaki başlık kullanılmaz.
- **Klasörlerin anlamını siz belirlersiniz:** Klasör listesinde sağ tıklayıp "Sanatçı / Tür / Grup / Albüm / Etiket / Yok say" seçeneklerinden birini seçersiniz. Fotoğraflarda adı yıl olan üst klasörün (`2019\Tatil`) içindeki klasör albüm, üst klasör de fotoğrafın yılı sayılır (çekim tarihinden farklı olsa bile).
- **iTunes tarzı gezinme ve puanlama:**
  - Listelerde Ctrl ile birden fazla değer seçilebilir; sayılar diğer filtrelere göre güncellenir.
  - Tek bir klasörü bulmak için arama kutusuna adını yazmak yeterli: adı uyan klasörler yerleriyle birlikte kutunun altında çıkar, tıklayınca yalnız o klasör (alt klasörleriyle) gösterilir. Aynı adlı klasörler "Klasör" listesinde arayınca da tek tek seçilebilir. Aramada büyük/küçük harf ve i/ı/İ farkı önemsizdir.
  - Her listenin başındaki "(Sanatçısı olmayan)", "(Albümü olmayan)" gibi satırlar bilgisi eksik dosyaları bulmayı kolaylaştırır.
  - "Puan" listesi tam yıldız sayısına göre süzer (örneğin yalnız 3 yıldızlılar ya da puansızlar; Ctrl ile birkaçı birden). Araç çubuğundaki "Puan ≥" ise en az o kadar yıldızı olanları gösterir.
  - Puan sütununda silik yıldızlar görünür; fareyle üzerine gelince vereceğiniz puan yanar, tıklayınca kaydedilir. 1–5 ve 0 tuşları da çalışır.
  - Liste görünümünde sütun başlığına tıklayarak sıralama.
- **Küçük resimler:** Videolarda FFmpeg ile, fotoğraflarda Windows'un kendi resim çözücüsüyle arka planda üretilir; telefonla dik çekilmiş fotoğraflar doğru yönde gösterilir. Ekranda görünenler öne alınır.
- **Kapak resimleri:** Video klasöründeki `front`, `cover`, `folder`, `poster`, `back` adlı resimler fotoğraf sayılmaz; o klasördeki videonun kapağı olarak gösterilir.
- **Fotoğraflar:** Çekim tarihi ve makine bilgisi okunur (sütun ve sıralama olarak da); seçilen fotoğraf sağ panelde büyük gösterilir; ayrı bir fotoğraf görüntüleyici seçilebilir.
- **Çekildiği yer (yalnızca fotoğraflarda):** Fotoğrafın içinde konum (GPS) varsa uygulama onu ilçe ve ile çevirir ("Çeşme, İzmir"); yurt dışında şehir ve ülke yazar ("Roma, İtalya"). Bunu programın içindeki yer listesiyle yapar, konum hiçbir yere gönderilmez. Ad, en yakın yerleşim merkezine göre bulunur; ilçe sınırlarında komşu ilçe çıkabilir, 50 km içinde bir yer yoksa boş kalır. Sol panelde "Yer" listesi vardır; arama, sıralama, sütun ve düzenleme şablonunda `{Yer}` olarak da kullanılır. Yeri tek ya da çok sayıda fotoğrafa elle yazabilir veya değiştirebilirsiniz; Türkiye'nin il ve ilçeleri yazarken önerilir. Elle yazdığınız yer dosyaya da yazılır: JPEG'de şehir / il / ülke alanlarına ve etiket olarak, PNG ve HEIC'te yalnızca etiket olarak. Konumdan bulunan yer dosyaya yazılmaz; dosyadaki konum hiç değiştirilmez.
- **Müzik:** MP3, M4A, FLAC, WAV, OGG, Opus, WMA, AAC, AIFF ve benzeri dosyalar. Sanatçı, albüm, başlık, parça numarası ve yıl dosyanın içinden okunur; şarkının içindeki kapak resmi ya da klasördeki `folder.jpg` / `cover.jpg` gösterilir. Parça ve yıl sütunları; albüme göre sıralamada parça sırası korunur. Ayrı bir müzik çalar seçilebilir; çalar seçilmemişse birden fazla şarkı bir çalma listesi olarak açılır.
- **Bütün fotoğraf arşivini düzenleme:** Fotoğraf sekmesinde "Düzenle…" arşivinizdeki her klasörü bir satırda gösterir ve adına bakarak ne yapılacağını önerir:
  - **Albüm (olay):** `2016 Kapadokya` → `2016\Kapadokya`. Klasörün yılı yanlış ya da eksikse satıra yılı yazarsınız.
  - **Kişilere göre:** Telefon, program, tarih ve kişi adlı klasörler yüz tanımanın bulduğu (ya da sizin yazdığınız) kişilere göre dağıtılır: `2017\Ayşe`, `2017\Ayşe & Veli`, üç ve daha fazla kişide `2017\Birlikte`.
  - **Yerinde kalsın:** Belge, logo, ekran görüntüsü ve gizli klasörler için önerilir.
  - Önerileri değiştirebilir, yeni klasörleri fotoğraf sayılarıyla önceden görebilir, hepsini ya da yalnız seçtiğiniz klasörleri taşıyabilirsiniz. Yanlış olabilecek kişi adları varsa pencere önce onları düzeltmenizi önerir. Canlı fotoğrafların aynı adlı videoları (`IMG_1.mov`) ve `.aae` / `.xmp` dosyaları fotoğrafla birlikte gider. Fotoğrafı olmayan videolar da kendi çekim tarihlerine ve klasörün seçimine göre taşınır; fotoğraf listesine eklenmezler. Yılı bulunamayan fotoğraflar "Yılı bilinmeyen" klasöründe toplanır. "Son düzenlemeyi geri al" her şeyi eski yerine döndürür. Düzenlenmiş bir klasörün adını ya da yılını sonradan satırında değiştirirseniz içindekiler yeni yerine taşınır.
  - Fotoğrafın yılı çekim tarihinden, yoksa dosya adındaki tarihten (`IMG-20171203-WA0001.jpg`) alınır. Dosya adındaki yıl daha eskiyse o geçerlidir, çünkü bazı programlar kopyalarken çekim tarihini değiştirir.
- **Benzer videolar ve fotoğraflar:** Araç çubuğundaki "≈ Benzerler" menüsü kopyaları gruplar halinde gösterir (önce kesin kopyalar, sonra "kopya olabilir" denenler ve parçalar); her dosyanın boyutu, çözünürlüğü, süresi ve puanı yan yanadır. Dosyayı oradan açabilir, klasöründe gösterebilir ya da Geri Dönüşüm Kutusu'na gönderebilirsiniz. Kopya videolarda hangisinin tutulacağı ("TUT") ve hangisinin silinebileceği ("SİLİNEBİLİR") nedeniyle birlikte yazar: çözünürlüğü yüksek olan kalır, çözünürlük aynıysa boyutu küçük olan. Kesin olmayan kopyalarda ve parçalarda öneri turuncu görünür ve "önce bakın" der. "Fazla kopyaları işaretle" bu öneriye göre yalnız kesin olanları işaretler (fotoğraflarda çözünürlüğü, sonra dosyası en büyük olan kalır); siz silmeden hiçbir dosyaya dokunulmaz. "Farklı" dediğiniz dosyalar bir daha birlikte gösterilmez.
  - **Videolar** yalnızca en az bir sanatçısı ortak olan videolarla karşılaştırılır. Süresi ve küçük resmi yakın olanların beş ayrı anına bakılır; boyutu, kalitesi, biçimi ya da siyah kenarları farklı kopyalar da bulunur. İsterseniz "Kesilmiş, kısaltılmış kopyaları da ara" seçeneği her videoyu bir kez baştan sona okur ve uzun bir videodan alınmış parçaları yeriyle birlikte gösterir ("0:15 – 0:40 arası"). Bu uzun sürer; durdurulabilir, sonra kaldığı yerden devam eder. FFmpeg gerekir.
  - **Fotoğrafların** hepsi birbiriyle karşılaştırılır. Aynı çekimin başka boyutta, kalitede ya da biçimdeki (HEIC / JPEG) kopyaları bulunur; art arda çekilmiş benzer kareler istenirse ayrıca gösterilir ve kopya sayılmaz. Döndürülmüş ya da kırpılmış kopyalar bulunmaz.
- **Yakın yazılmış adlar:** Aynı menüde, birkaç harf farkla yazılmış sanatçı, kişi, tür, grup, albüm ve etiketler ("Ada Star" / "Ada Starr") çiftler halinde listelenir. Doğru yazılışa tıklayınca öteki dosyalar da o adı alır; "Geri al" ile dönülür, "Farklı" denen çift bir daha sorulmaz. Bir alana yazarken de yakın yazılmış adlar öneri listesinin sonunda çıkar.
- **Dosya boyutu:** Izgarada her resmin köşesinde, listede kendi sütununda görünür (boyuta göre sıralanabilir). Durum çubuğu listedeki dosyaların, sağ panel seçili dosyaların toplam boyutunu gösterir.
- **Klasörleri iTunes gibi düzenleme:** "Düzenle…" penceresi, dosyaların bilgilerine göre gideceği yeri önce önizleme olarak gösterir; onaylarsanız taşır. Şablonlar türe göre ayrıdır ve değiştirilebilir (varsayılanlar: video `{Sanatçı}\{Grup}\{Albüm}\{Başlık}` — grup girilmişse sanatçı klasörünün içinde grup klasörü açılır, boş kalan parçalar atlanır; fotoğraf `{Yıl}\{Albüm|Kişiler}\{Dosya}` — albüm yoksa fotoğraftaki kişilerin klasörü kullanılır: `2019\Ayşe`, iki kişide `2019\Ayşe & Veli`, üç ve daha fazla kişide `2019\Birlikte`, kimse yoksa yalnızca `2019`; müzik `{Sanatçı}\{Albüm}\{Parça} {Başlık}`). Altyazı, .nfo ve şarkı sözü dosyaları kendi dosyasıyla birlikte, kapak resimleri, klasördeki dosyalar hep birlikte aynı yere gidiyorsa onlarla taşınır; kısayollar güncellenir; hiçbir dosyanın üzerine yazılmaz. Birden fazla sanatçısı olan dosya ilk sanatçının klasörüne taşınır; diğer sanatçıların klasörlerine ona giden bir kısayol (`.lnk`) eklenir (şablonda `{Sanatçı}` varsa). "Son düzenlemeyi geri al" ile her şey eski yerine döner, eklenen kısayollar silinir. Bilgileri kaydettiğinizde dosyanın yeri değişecekse ya da yeni bir sanatçı eklediyseniz uygulama taşımak ya da kısayol eklemek isteyip istemediğinizi sorar.
- **Düzenleme ve dosya bilgileri:**
  - Tek ya da çok sayıda dosyanın başlığını, sanatçısını, türünü, grubunu, albümünü ve etiketlerini değiştirebilirsiniz. Seçili dosyalarda değerler farklıysa alan "(çeşitli)" görünür; kutuya tıklayınca hangi değerin kaç dosyada olduğu listelenir.
  - Yazarken kutunun altında o alanda daha önce kullanılmış değerler önerilir; ▾ düğmesi (ya da F4) bütün listeyi açar, tıklanan değer kutuya eklenir ya da çıkarılır. Listede olmayan değerler de serbestçe yazılabilir.
  - **Yıl** kutusu: şarkılarda dosyadaki yıl, fotoğraflarda çekim yılı hazır gelir, değiştirilebilir. Kutu boşsa klasör düzenlemede yıl klasörü yapılmaz. Şarkılarda yıl dosyaya da yazılır.
  - Değişiklikler dosyaya da yazılır (Ayarlar'dan kapatılabilir): MP4, M4V, MOV, WMV ile MP3, M4A, FLAC ve WMA'da Windows'un kendi yöntemiyle (Gezgin'de Özellikler > Ayrıntılar'da görünür; MP3'te etiketlerin, FLAC'ta puan ve etiketlerin yeri yoktur). MKV'de dosyanın kendi etiket alanına, uygulamanın içinde gelen [MKVToolNix](https://mkvtoolnix.download/) parçalarıyla yazılır; MKVToolNix kuruluysa o kullanılır. MKV'ye yazdıktan sonra sonuç dosyadan yeniden okunup doğrulanır. Dosya o sırada bir oynatıcıda ya da başka bir programda açıksa bilgiler bekletilir ve dosya kapanınca kendiliğinden yazılır; bekleyen dosyaların sayısı alttaki durum satırında görünür. "Düzenle…" ile taşınan dosyalara da klasör adlarından gelen bilgileri yazılır. Ayarlar'daki "Eksik bilgileri dosyalara yaz" düğmesi, uygulamada düzenlenmiş bütün dosyalara bakar ve bilgisi eksik olanları tamamlar; dosyaların değiştirilme tarihi korunur, önceki bilgiler veri klasöründeki `dosyalardaki-eski-bilgiler.jsonl` dosyasına kaydedilir.
  - Windows Gezgini MKV dosyalarının puanını kendiliğinden göstermez; ücretsiz [Icaros](https://github.com/Xanashi/Icaros) eklentisi kuruluysa gösterir (Gezgin'den değiştirilemez). Ayarlar'da Icaros'un kurulu olup olmadığı görünür.
  - **Yüzler:** Tek bir fotoğraf seçiliyken önizlemedeki "👤 Yüzler…" düğmesi fotoğrafı büyük açar ve yüzleri bulur. Bir yüze tıklayıp kişinin adını yazarsınız; bulunamayan bir yüz için fareyle kutu çizebilirsiniz. Çok arka plandaki küçük yüzler gösterilmez ve hiçbir yerde sorulmaz. Başka fotoğraflarda isim verdiğiniz birine benzeyen yüzün altında "Ad?" önerisi çıkar; ✓ ile onaylarsınız. Bir kişiye isim verdikten sonra uygulama bütün fotoğrafları arka planda tarar ve o kişiyi diğer fotoğraflarda da arar. Bulduklarını araç çubuğundaki "👤 Kişiler" düğmesinde sorar (Evet / Hayır / Başka biri…). Picasa, Lightroom gibi programların dosyaya yazdığı isimli yüzlerden de yararlanır, ama yalnızca onlara dayanarak sormadan isim eklemez. En az 5 yüzünü doğruladığınız kişiler, çok benzediğinde sorulmadan eklenir ve dosyaya yazılır. Kendiliğinden eklenenler aynı pencerede "Otomatik eklenenler" sekmesinde durur; "Yanlış" derseniz isim fotoğraftan ve dosyadan kaldırılır. Pencerede tek bir kişinin yüzleri seçilip topluca onaylanabilir; her kişide en az benzeyenler en üstte gösterilir. "Hepsine evet" ve "Önerileri onayla" ile toplu onaylananlar tanımaya örnek olmaz; tek tek onayladıklarınız olur. "Hayır" dediğiniz yüzlere benzeyenler de elenir. **Kişileri eğitme:** Aynı penceredeki "🎓 Kişileri eğit…" düğmesi bir kişinin bütün yüzlerini, birbirine benzeyenler bir arada olacak şekilde gösterir. Bir grubun tamamı için "Evet", "o değil" ya da "başka biri" diyebilir, "Tek tek bak" ile grubun içinden yüz seçebilirsiniz. İki kişi birbirine karışmışsa grup uyarıyla gösterilir. İsimsiz yüzler de aynı şekilde gruplanır; gruba tek seferde isim verebilir ya da "Yok say" diyebilirsiniz. Yok saydığınız yüzler ve başka fotoğraflarda onlara çok benzeyenler hiçbir yerde yeniden önerilmez; "Yok sayılanlar" listesinde görebilir, "Yeniden sor" ile geri alabilirsiniz. **Toplu düzeltme:** En az 5 yüzü doğrulanmış kişiler varsa aynı pencerenin başındaki "⚡ Şüpheli adlar" satırı, doğrulanmamış adları doğruladığınız yüzlerle karşılaştırır ve büyük olasılıkla yanlış olanları "eski ad → doğru ad" ya da "bu kişiye benzemiyor" diye gruplar. Grupları tek tek ya da "Hepsini düzelt" ile bir seferde düzeltirsiniz; doğruladığınız yüzlere dokunulmaz, düzeltilenler tanımaya örnek olmaz. "Geri al" son değişiklikleri sırayla (en çok 20) geri alır. **Ad değiştirme ve birleştirme:** "Adını değiştir / birleştir…" bir kişinin adını bütün fotoğraflarda değiştirir; var olan bir kişinin adını yazarsanız ikisi tek kişi olur. **Kişiyi silme:** "Kişiyi sil…" adı bütün fotoğraflardan kaldırır ve yüzü unutur; fotoğraflar silinmez, "Geri al" ile dönülür. Başka bir programda kırpılan ya da döndürülen fotoğrafın yüzleri yeniden taranır. Arka plan taraması Ayarlar'dan kapatılabilir. Yüz bulma ve tanıma tamamen bilgisayarda çalışır, fotoğraflar hiçbir yere gönderilmez. İsimler ve yüz kutuları dosyaya yazılır; tanıma için kullanılan "yüz izleri" yalnızca uygulamanın veritabanında tutulur.
  - JPEG fotoğraflarda puan ve etiketler Windows'un yöntemiyle; fotoğraftaki kişiler üç standarda birden yazılır: Microsoft (Gezgin'de "Kişiler"), MWG yüz bölgeleri ve IPTC "Person In Image". Kişiler ve albüm ayrıca etiket olarak da yazılır (Apple Fotoğraflar gibi yalnızca etiket okuyan programlar için). Bilgiler dosyanın bir kopyasına yazılır; görüntü verisi ve arkasındaki ekler (iPhone'un HDR ve derinlik görüntüleri gibi) orijinalden olduğu gibi alınır. Sonra pikseller orijinalle karşılaştırılır, en küçük fark varsa orijinale dokunulmaz.
  - PNG ve HEIC fotoğraflarda da puan ve etiketler Windows'un yöntemiyle yazılır; kişiler ve albüm bu biçimlerde yalnızca etiket olarak yazılır (yüz kutuları yazılmaz). Önce dosyanın bir kopyasına yazılır; kopyanın görüntüsü orijinalle nokta nokta aynıysa orijinalin yerine konur, değilse orijinale dokunulmaz. PNG'yi Windows yeniden kaydettiği için dosya boyutu biraz değişebilir; görüntü değişmez. HEIC'e yazmak için Windows'ta Microsoft'un HEIF Görüntü Uzantıları kurulu olmalıdır. GIF, WebP ve BMP dosyalarına yazılmaz; bilgileri yalnızca uygulamada tutulur.
- **Dosya işlemleri (sağ tık menüsü):** Oynat, klasörde göster (Gezgin dosya seçili olarak açılır), yeniden adlandır (o videoyu gösteren kısayollar da güncellenir), Windows özellikleri, sil. Sil (ya da Delete tuşu) sormadan **Geri Dönüşüm Kutusu'na** taşır; puan ve etiketleri uygulamada saklanır, geri yüklenince geri gelir.
- **Arşiv:** Sağ tıklayıp "Arşive kaldır" dediğiniz fotoğraf, video ya da şarkılar listede, sol paneldeki sayılarda, aramada, öneri listelerinde ve kişi önerilerinde görünmez. Üstteki "🗄 Arşiv" düğmesine basıp PIN'i yazınca yalnızca arşivdekiler listelenir; "Arşivi kapat" ya da uygulamayı kapatmak onları yeniden gizler. PIN ilk kez arşive bir şey kaldırırken belirlenir (4–12 rakam), Ayarlar'dan değiştirilebilir; unutulursa sıfırlanamaz. Dosyalar yerinde kalır, Windows Gezgini'nde görünmeye devam eder; arşiv bilgisi dosyaya yazılmaz, yalnızca uygulamanın veritabanında tutulur. Arşiv kapalıyken arşivdeki dosyaların küçük resimleri diskte tutulmaz.
- **Klasör izleme:** Uygulama açıkken klasöre eklenen, silinen ya da adı değişen videolar birkaç saniye içinde listeye yansır. Gezgin'de adı değişen video tanınır ve bilgilerini korur.
- **Oynatma:** Çift tıklayın ya da Enter'a basın. Video Windows'un varsayılan programında ya da Ayarlar'da seçtiğiniz oynatıcıda (örneğin VLC) açılır.
- Uygulamanın kendi bilgileri `%LocalAppData%\Mediarium` klasöründe tutulur. Videoların (`videos.db`), fotoğrafların (`photos.db`) ve müziklerin (`music.db`) veritabanı ayrıdır; ayarlar `settings.db` dosyasındadır. Eski sürümlerin tek veritabanı ilk açılışta bunlara bölünür, kendisi `library-old.db` adıyla yedek kalır.

## Yol haritası

1. ✅ Videolar, mevcut düzenin içeri alınması, filtreleme, oynatma (v0.1)
2. ✅ Dosyaya bilgi yazma ve dosyadan okuma, yeniden adlandırma, silme, klasör izleme (v0.2)
3. ✅ Albüm alanı (v0.3), fotoğraf desteği (v0.4)
4. ✅ iTunes gibi klasörleri düzenleme (önizlemeli ve geri alınabilir), müzik desteği (v0.5)
5. ✅ Fotoğraflarda yüz bulma, isim verme; tanınan kişileri arka planda bulup ekleme (v0.6)

## Gereksinimler

- Windows 10 (2004 sürümü veya sonrası) ya da Windows 11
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

Yüz bulma ve tanıma için exe'nin içinde değiştirilmemiş iki model vardır (ayrıntı: [src/Mediarium/Tools/FaceModels/OKUBENI.txt](src/Mediarium/Tools/FaceModels/OKUBENI.txt)):

- [YuNet](https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet) yüz bulma modeli — Copyright (c) 2020 Shiqi Yu, MIT lisansı ([metin](src/Mediarium/Tools/FaceModels/YuNet-LICENSE.txt))
- [SFace](https://github.com/opencv/opencv_zoo/tree/main/models/face_recognition_sface) yüz tanıma modeli (int8) — Yaoyao Zhong, OpenCV Zoo; Apache License 2.0 ([metin](src/Mediarium/Tools/FaceModels/SFace-LICENSE.txt))
- Modeller Microsoft'un [ONNX Runtime](https://github.com/microsoft/onnxruntime) kütüphanesiyle (MIT) çalıştırılır.

Konumdan yer adı bulmak için [GeoNames](https://www.geonames.org/) verisinden üretilmiş bir liste kullanılır (CC BY 4.0; yalnızca adlar ve konumlar alındı, bazı adlar Türkçeleştirildi, birkaç ilçe eklendi: [ayrıntı](src/Mediarium/Tools/Places/LICENSE.txt)).

*Place names come from [GeoNames](https://www.geonames.org/) data, CC BY 4.0, modified (see the link above).*

*Face finding and recognition use the unmodified YuNet (MIT) and SFace int8 (Apache 2.0) models from OpenCV Zoo, run with ONNX Runtime (MIT).*
