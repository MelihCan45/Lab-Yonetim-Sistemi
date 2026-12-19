# Lab Yönetim Sistemi – Geliştirme Notları

Bu sürüm, önceki raporlama ve puanlama paketinin üzerine hazırlanmıştır. Avalonia ve mevcut SQLite verileri korunmuş, proje .NET 10 hedefleyecek şekilde güncellenmiştir. Öğretmen keşfi için UDP tabanlı LAN taraması ile öğrenci tarafındaki öğretmen seçimi, IP-seçimli sürümdeki üç dosyadan alınarak bu sürüme uygulanmıştır.

## Bu sürümde yapılanlar

- Öğretmen paneline **Raporlama ve Analiz** ekranı eklendi.
- Genel teslim sayısı, öğrenci sayısı, puan ortalaması, başarı oranı, en yüksek ve en düşük puan hesaplanıyor.
- Rapor ana ekranında tüm sınavlar listelenir; henüz katılımcısı olmayan sınavlar da görünür. Her sınav kartında katılımcı, teslim sayısı, ortalama, durum ve oluşturulma bilgisi yer alır.
- Bir sınav seçildiğinde **Genel Bakış**, **Öğrenci Sonuçları** ve **Soru Analizi** sekmeleri açılır. Genel bakışta katılımcı sayısı, sınıf ortalaması, en yüksek/en düşük puan ve puan dağılımı gösterilir.
- Öğrenci sonuçlarında seçilen sınavın katılımcı listesi ve öğrencinin diğer sınavlardaki performans geçmişi gösterilir. Anlaşılması zor olan genel “Öğrenci Ortalamaları” listesi kaldırılmıştır.
- Soru bazında başarı istatistikleri için `StudentAnswers` tablosu eklendi. Yeni teslimlerde soru yanıtları kaydedilir; eski teslimlerde geçmişe dönük yanıt kaydı bulunmadığından soru analizi yalnızca yanıtı kaydedilmiş teslimleri kapsar.
- Öğrenci teslim paketine soru bazlı cevap kayıtları eklendi; ağ üzerinden öğretmene iletilen sonuçla birlikte merkezi veritabanına kaydediliyor.
- Excel'de açılabilen UTF-8 CSV sonuç dışa aktarımı eklendi.
- `CodeSubmissions`, `TestCaseResults` ve `CodeAnalysis` tabloları, sonraki güvenli kod değerlendirme entegrasyonu için eklendi.
- Yeni kullanıcı kayıtlarında PBKDF2-SHA256 parola hash'i kullanılıyor. Eski düz metin parolalar başarılı ilk girişte otomatik olarak hash'e yükseltiliyor.
- Paket içindeki mevcut kullanıcı parolaları PBKDF2-SHA256 ile hash'lendi; kullanıcı kayıtları korunmuştur.
- Kayıt ekranındaki parola alanı yıldızlı gösterilecek şekilde ayarlandı.
- `ExamResults.Details` eski veritabanları için veri kaybetmeden migrate ediliyor.

## Final isterleri ve kalan teslim çalışmaları

- Öğrenci C editörü, derleme, test case değerlendirmesi, otomatik puanlama ve deneysel zaman/bellek analizi eklendi.
- C analiz sonuçları öğretmen raporlama ekranına ve seçili sınav PDF/Excel çıktısına bağlandı.
- Karmaşıklık sınıflandırması test senaryolarından elde edilen yaklaşık deneysel tahmindir; ekip tarafından farklı algoritma örnekleriyle doğrulanmalıdır.
- IEEE biçiminde en az dört sayfalık teknik rapor, UML/akış diyagramları, çoklu bilgisayar LAN testi ve demo provası ekip tarafından tamamlanmalıdır.

**Güvenlik notu:** Öğrenci tarafından gönderilen C kodu, Docker/benzeri izolasyon kurulmadan ana bilgisayarda doğrudan çalıştırılmamalıdır. Bu nedenle bu pakette güvensiz bir `Process.Start` tabanlı kod çalıştırıcı eklenmemiştir. Kod çalıştırma motoru, laboratuvar bilgisayarlarında ortak ve doğrulanmış bir sandbox ortamı seçildikten sonra tamamlanmalıdır.

## Çalıştırma

1. Herhangi bir .NET 10 SDK'sı (10.0.100 veya daha yeni) kurulu olmalı.
2. `src/App` klasöründe `dotnet restore` çalıştırın.
3. `dotnet run` ile uygulamayı başlatın.
4. Öğretmen panelinde **Raporlama ve Analiz** menüsünü açın.

İlk çalıştırmada eski SQLite şeması silinmez; eksik tablolar/kolonlar oluşturulur. Rapor ekranındaki başarı eşiği varsayılan olarak 50 puandır.


## Bu sürümde eklenen iyileştirmeler
- Sınav oluşturma ve düzenleme ekranında girilen süre doğrulanır ve sınav kaydına aynen yazılır (1-600 dakika). Öğrenci sayacı bu kaydedilmiş süreyi kullanır.
- Öğrencinin sınavı başlatması ile teslim etmesi arasındaki süre saniye cinsinden kaydedilir; öğrenci geçmişinde, öğretmen raporunda ve CSV dışa aktarımında gösterilir.
- Öğrenci paneline kişisel karşılama, sınav özeti, cevaplanan soru sayacı ve geçmiş sınavlarda süre bilgisi eklendi.
- Öğretmen sınav listesinden seçili sınavı onay penceresiyle silebilir; bağlı sınav sonuçları, yanıtlar ve kod değerlendirme kayıtları birlikte temizlenir.
- Eski `egetmen` hesabı ilk açılışta parolası korunarak `ogretmen` kullanıcı adına taşınır.
- Mevcut SQLite verileri silinmeden yeni süre alanları için otomatik şema geçişi yapılır.

## Kontrol notu
Bu düzenleme ortamında .NET SDK bulunmadığından `dotnet build` çalıştırılamadı. Proje hedefi `net10.0`, `global.json` SDK sürümü `10.0.400` ve `rollForward` ayarı `latestFeature` olarak yapılandırılmıştır. Teslimden önce macOS ve Windows üzerinde `dotnet restore` ve `dotnet build` ile derleme doğrulaması yapılmalıdır.


## Raporlama / puanlama güncellemesi
- Soru havuzuna her soru için puan alanı eklendi (0'dan büyük, en fazla 100); varsayılan 10 puandır. Eski kayıtlar veri kaybetmeden 10 puanla migrate edilir.
- Kodlama soruları dahil tüm soru türlerinde puan soru kaydıyla saklanır ve öğrenciye sınav sırasında gösterilir.
- Sınav puanı, doğru yanıtlanan soruların ağırlıklı puanları üzerinden 100'lük ölçeğe normalize edilir.
- Öğretmen rapor detayından seçili sınavın sonuçlarını yayınlayabilir. Öğrenci geçmiş sınav ekranı yalnızca yayınlanmış sonuçları gösterir; sonuçları öğretmen bilgisayarından ağ üzerinden yenileyebilir.
- Rapor dışa aktarımı seçili sınava ait gerçek `.xlsx` Excel dosyası ve PDF (sınav özeti + katılımcı sonuç tablosu) üretir. Dosyalar Masaüstüne kaydedilir.
- Yeni paket için ClosedXML ve QuestPDF bağımlılıkları eklendi; ilk açılışta `dotnet restore` gerekir.

**Derleme durumu:** Bu çalışma ortamında .NET SDK bulunmadığı için derleme/çalıştırma testi yapılamadı. AXAML XML dosyaları doğrulandı; teslim öncesinde macOS ve Windows üzerinde `dotnet restore` ve `dotnet build` çalıştırılmalıdır.


## 15.12.2026 arayüz ve sınav giriş güncellemeleri
- SDK sabitlemesi `10.0.400` ve `latestFeature`; uygulama hedefi `net10.0` olarak güncellendi.
- Öğretmen panellerindeki dar sabit içerik genişlikleri kaldırılarak ekran genişliğine yayılması sağlandı.
- Rapor detayında yalnızca teslim, katılımcı ve başarı bilgileri gösteriliyor; yayınlama butonu ayrı satıra alındı.
- PDF ve Excel dışa aktarımları seçili sınava göre oluşturuluyor.
- Sunucu veritabanında `ExamAttempts` tablosu ile öğrenci/sınav bazında tek giriş hakkı atomik olarak rezerve ediliyor; eski teslimler de geriye dönük kilitleniyor.
- Öğrenci paneli üç sekmeye ayrıldı: Aktif Sınavlar, Sınavlarım, Sınav Sonuçlarım.


## C derleme / test / analiz entegrasyonu
- Öğrenci sınav ekranındaki C kod editöründen kodu öğretmen sunucusuna gönderip derleyebilir ve test edebilir.
- Derleme ve çalıştırma öğretmen bilgisayarında Docker içindeki `gcc:14` imajında yapılır; öğrenci bilgisayarlarında Docker gerekmez.
- Test senaryoları öğretmen veritabanından alınır; gizli testlerin beklenen çıktıları öğrenciye gönderilmez.
- Konteynerde ağ erişimi kapalıdır; bellek, CPU ve süreç sayısı sınırlandırılır; salt okunur kök dosya sistemi ve geçici çalışma klasörü kullanılır. Docker bulunmazsa C kodu ana işletim sisteminde çalıştırılmaz.
- Geçen test oranı ve öğretmenin belirlediği test/karmaşıklık ağırlıkları kod sorusu puanına uygulanır.
- Zaman ve tepe bellek kullanımı Linux konteynerinde `wait4/getrusage` ile ölçülür. Karmaşıklık sınıfı farklı test girdilerindeki ölçümlere dayalı yaklaşık deneysel tahmindir; statik/matematiksel kesinlik iddiası taşımaz. En az üç farklı girdi boyutu kullanılmalıdır.
- C derleme/test sonuçları `CodeSubmissions`, `TestCaseResults` ve `CodeAnalysis` tablolarına yazılır; seçili sınavın raporlama ekranı, PDF ve Excel çıktısına eklenir.

### Öğretmen bilgisayarında ilk kurulum
1. Docker Desktop kurup açın ve Linux container modunda çalıştığını doğrulayın.
2. Terminalde `docker pull gcc:14` komutunu bir kez çalıştırın.
3. Öğretmen uygulamasını başlatın ve bir C sorusunu en az üç farklı girdi boyutlu test senaryosuyla sınayın.
4. Öğrenci bilgisayarları aynı LAN/Wi-Fi ağına bağlı olmalı; öğrenci tarafında Docker kurulması gerekmez.

**Önemli sınırlama:** Docker izolasyonu sınav ortamı için ek koruma sağlar ancak tek başına mutlak güvenlik garantisi değildir. Üretim/kurumsal kullanımda ayrı bir değerlendirme makinesi, güncel Docker Engine, güvenlik güncellemeleri ve ağ/firewall kuralları önerilir.


## 19.12.2026 hata düzeltmeleri
- **Klasik soru puanlaması:** Öğrencinin cevabı anahtar ifadenin bir parçasıysa (ör. "merge sort" için "e") artık doğru sayılmıyor. Birebir, boşluksuz eşleşme veya cevabın anahtar ifadeyi bütün olarak içermesi doğru sayılır.
- **Karmaşıklık analizi:** Ölçülen koda `-O0` uygulanıyor (`-O2` basit döngüleri tamamen siliyordu). Boş bir programın süresi her değerlendirmede ölçülüp sonuçlardan çıkarılıyor, belleğin sabit kısmı en küçük girdideki ölçümle çıkarılıyor. Gürültü seviyesinin (2 ms / 512 KB) altında kalan farklar sayılmıyor. Büyüme ölçülemiyorsa karmaşıklık puanı uygulanmıyor ve puan yalnızca testlerden veriliyor. O(n) ile O(n log n), süre/model oranının hangisinde daha sabit kaldığına bakılarak ayrılıyor. Güvenilir sonuç için büyük N kullanılmalı (ör. O(n): 10000 / 1000000 / 100000000, O(n²): 1000 / 10000 / 30000).
- **Öğrenci sınav ekranı:** Sınav sırasında sekmeler ve sunucu ayarları kilitleniyor. "Çıkış Yap" düğmesi sınav sırasında "Teslim Et ve Çık" oluyor. Uygulaması kapanan öğrenci süresi bitmediyse aynı sınava kaldığı yerden (kalan süreyle) tekrar girebiliyor. Kalan süre öğretmen bilgisayarının saatine göre hesaplanıyor. Teslim ağ hatası yüzünden başarısız olursa sayaç durmuyor; süre dolduktan sonraki otomatik teslim 10 saniyede bir yeniden deneniyor.
- **Sunucu portu:** 5000 doluysa (macOS'ta AirPlay Alıcısı) 5050, sonra 5100 deneniyor. Öğretmen ekranı gerçek durumu ve portu gösteriyor. Öğrenci IP kutusuna `192.168.1.25:5050` biçiminde port yazılabiliyor; taramada port otomatik geliyor.
- **Sınav kapatma:** "Oluşturduğum Sınavlar" ekranında "Sınavı Kapat" düğmesi var. Kapatılan sınava yeni giriş yapılamıyor; içerideki öğrenciler süreleri bitene kadar teslim edebiliyor.
- **Yayındaki sınav:** Bir öğrenci giriş yaptıktan sonra sınavın soru listesi değiştirilemiyor (başlık, açıklama, süre değiştirilebilir). Düzenleme kaydedilince form temizleniyor (önceden tekrar "Yayınla"ya basmak kopya sınav oluşturuyordu).
- **Soru silme:** Sınavda kullanılan bir soru silinmek istenirse ham SQLite hatası yerine hangi sınavlarda kullanıldığı söyleniyor.
- **Ad-soyad çakışması:** Aynı ad-soyadla farklı bir hesap aynı sınava giremiyor (sonuçlar ad-soyadla tutulduğu için karışıyordu).
- **Taslak sınavlar:** Taslak sınavların soruları ağdan istenemiyor. Öğrenci sunucudan soru alamazsa kendi bilgisayarındaki veritabanına düşmüyor.
- **Veritabanı ve log konumu:** `system.db` ve `logs/` artık uygulamanın başlatıldığı klasöre göre değil, kullanıcı klasöründe sabit yerde: Windows'ta `%LOCALAPPDATA%\LabYonetimSistemi`, macOS'ta `~/Library/Application Support/LabYonetimSistemi`. Eski konumdaki `system.db` ve log dosyası ilk açılışta bir kez kopyalanıyor.
- Küçükler: CSV'deki çift BOM kaldırıldı, giriş ekranında kullanıcı adının başındaki/sonundaki boşluklar yok sayılıyor, `global.json` her .NET 10 SDK'sıyla derlenecek şekilde `10.0.100` + `latestFeature` yapıldı.

**Bilinen sınırlama:** Öğrenci girişi öğrencinin kendi bilgisayarındaki veritabanında yapılıyor; öğretmen sunucusu öğrencinin kimliğini ayrıca doğrulamıyor. Gerçek kimlik doğrulama için öğrenci girişinin ağ üzerinden öğretmen veritabanında yapılması gerekir.
