# Lab Yönetim Sistemi – Geliştirme Notları

Bu dosya, projenin vize sürümünden final sürümüne kadar yapılan geliştirmeleri konu konu özetler. Kurulum ve kullanım için [README.md](README.md) dosyasına bakın.

**Ortam:** .NET 10 (`net10.0`), `global.json` içinde SDK `10.0.100` ve `rollForward: latestFeature` var, yani 10.0.100 veya daha yeni her .NET 10 SDK'sıyla derlenir. Arayüz Avalonia 12, veritabanı SQLite. Proje Windows, macOS ve Linux'ta `dotnet build` ile hatasız derlenmektedir.

---

## 1. Kimlik doğrulama ve hesaplar
- Eğitmen ve öğrenci için rol tabanlı giriş yapıldı.
- Parolalar PBKDF2-SHA256 ile hash'lenerek saklanıyor. Eski düz metin parolalar ilk başarılı girişte otomatik olarak hash'e yükseltiliyor.
- Eğitmen ve öğrenci kendi parolasını **Hesabım / parola değiştir** ekranından değiştirebiliyor.
- Eğitmen, **Öğretmenler** ekranından yeni eğitmen hesabı ekleyebiliyor.
- Kayıt ekranında parola alanı gizli gösteriliyor. Kullanıcı adının başındaki ve sonundaki boşluklar yok sayılıyor.
- Eski `egetmen` hesabı ilk açılışta parolası korunarak `ogretmen` kullanıcı adına taşınıyor.

## 2. Soru bankası ve sınav yönetimi
- Çoktan seçmeli, klasik ve C programlama soru türleri var. Her sorunun puanı ayrı belirleniyor (0'dan büyük, en fazla 100, varsayılan 10). Sınavın toplam puanı 100'ü aşamıyor.
- Sınav süresi 1–600 dakika arasında doğrulanıp kaydediliyor. Öğrenci sayacı bu süreyi kullanıyor.
- Sınav kapatılabiliyor: kapatılan sınava yeni giriş yapılamıyor, içerideki öğrenciler süreleri bitene kadar teslim edebiliyor.
- Bir öğrenci giriş yaptıktan sonra sınavın soru listesi değiştirilemiyor (başlık, açıklama ve süre değiştirilebilir).
- Sınav silinince bağlı sonuçlar, yanıtlar ve kod değerlendirme kayıtları da temizleniyor.
- Sınavda kullanılan bir soru silinmek istenirse hangi sınavlarda kullanıldığı söyleniyor.

## 3. Ağ ve sınav akışı
- Eğitmen girişinde TCP sunucusu açılıyor. Port 5000 doluysa (ör. macOS AirPlay Alıcısı) sırayla 5050 ve 5100 deneniyor. Eğitmen ekranında LAN IP'si ve port gösteriliyor.
- Öğrenci sunucuyu **Sunucuları Tara** ile bulabiliyor. Bu işlem her ağ kartının alt ağ yayın adresine UDP yayını gönderiyor. Yayın engelliyse (bazı Wi-Fi ağları ve güvenlik duvarları) aynı /24 alt ağdaki adresler TCP ile yoklanıyor. Öğrenci isterse IP (`192.168.1.25` veya `192.168.1.25:5050`) yazarak doğrudan da bağlanabiliyor.
- Sınav girişi sunucudaki `ExamAttempts` tablosuyla öğrenci ve sınav bazında tek seferlik ayrılıyor. Aynı ad-soyadla farklı bir hesap aynı sınava giremiyor.
- Kalan süre eğitmen bilgisayarının saatine göre hesaplanıyor. Uygulaması kapanan öğrenci süresi bitmediyse kaldığı yerden devam edebiliyor. Süre dolunca otomatik teslim yapılıyor, ağ hatasında 10 saniyede bir yeniden deneniyor.
- Sınav sırasında sekmeler ve sunucu ayarları kilitleniyor. "Çıkış Yap" düğmesi sınav sırasında "Teslim Et ve Çık" oluyor.
- Puanlama sunucu tarafında yapılıyor. Aynı anda gelen birden fazla teslim sırayla işleniyor. Veritabanında öğrenci ve sınav başına tek sonuç tutuluyor (benzersiz indeks), eski sürümlerden kalan çift kayıtlar açılışta temizleniyor.
- Taslak sınavların soruları ağdan istenemiyor. Öğrenci soruları yalnızca eğitmen sunucusundan alıyor.
- Öğrenci panelinde pencere daralınca sunucu seçme alanı sekmelerin üstüne binmiyor, alt satıra geçiyor.

## 4. C kodu değerlendirme
- Öğrenci sınav ekranında C kod editörü var.
- **Canlı derleme:** Öğrenci yazmayı 2 saniye bırakınca kod eğitmen bilgisayarında yalnızca derleniyor. gcc hata ve uyarıları satır numarasıyla editörün altında gösteriliyor. Bu derleme test çalıştırmıyor ve puanı değiştirmiyor. Kod değişmediyse yeniden derlenmiyor, aynı anda en fazla 3 derleme çalışıyor. Ayrıca bir **Derle** düğmesi de var.
- **Derle ve Test Et:** Kod öğretmen bilgisayarında Docker içindeki `gcc:14` imajında derlenip her test ayrı konteynerde çalıştırılıyor. Öğrenci bilgisayarlarında Docker gerekmiyor. Docker yoksa kod ana işletim sisteminde asla çalıştırılmıyor.
- Konteyner güvenliği: ağ kapalı, bellek/CPU/süreç sayısı ve dosya boyutu sınırlı, salt okunur kök dosya sistemi, yetkiler kaldırılmış (`--cap-drop ALL`, `no-new-privileges`). Test girdisi programa stdin üzerinden veriliyor (`docker run -i`).
- Çalışma hataları adıyla bildiriliyor: segmentation fault (core dumped), sıfıra bölme (SIGFPE), abort (SIGABRT), bus error, zaman sınırı, bellek ve CPU sınırı, sıfır dışı çıkış kodu.
- Gizli testlerin girdisi ve beklenen çıktısı öğrenciye gönderilmiyor. Teslimden önce puan ve karmaşıklık tahmini öğrenciye gösterilmiyor, öğrenci sadece derleme ve test geçti/kaldı bilgisini görüyor.
- Teslimde puanlanan kod çalıştırması cevap kaydına bağlanıyor. Derleyici mesajı ve her testte programın verdiği çıktı da saklanıyor.

## 5. Karmaşıklık analizi
- Ölçülen kod `-O0` ile derleniyor (`-O2` basit döngüleri tamamen silip ölçümü bozuyordu).
- Süre ve tepe bellek konteyner içinde `wait4/getrusage` ile ölçülüyor. 500 ms altındaki çalıştırmalar 3 kez tekrarlanıp en kısa süre alınıyor.
- Boş bir programın süresi ve en küçük girdideki süre taban kabul edilip ölçümlerden çıkarılıyor. Bellekte sabit kısım en küçük girdideki ölçümle çıkarılıyor.
- Gürültü filtresi: 1 ms ve 512 KB altındaki farklar ile en büyük ölçümün %2'sinden küçük değerler analize alınmıyor (Windows'ta küçük girdilerin süresi zamanlayıcı gürültüsü içinde kalıp O(n) kodu başka sınıf gibi gösteriyordu).
- Sınıflandırma log–log eğimine göre yapılıyor. O(n) ile O(n log n) arasındaki seçim süre/model oranının hangisinde daha sabit kaldığına bakılarak yapılıyor. Puanlamada O(n)≈O(n log n) ve O(1)≈O(log n) uyumlu sayılıyor, çünkü bu çiftler deneysel olarak güvenilir biçimde ayrılamıyor.
- Büyüme ölçülemezse karmaşıklık puanlamaya katılmıyor ve puanın tamamı testlerden veriliyor.
- Soru ekleme ekranında öneri: O(n) için `1000000 / 10000000 / 100000000`, O(n²) için `1000 / 10000 / 30000`.

## 6. Puanlama
- Çoktan seçmeli: seçilen şık cevap anahtarıyla aynıysa tam puan.
- Klasik: birebir veya boşluksuz eşleşme ya da cevabın anahtar ifadeyi bütün olarak içermesi doğru sayılıyor. Cevabın anahtarın sadece bir parçası olması (ör. "merge sort" için "e") doğru sayılmıyor.
- C: `soru puanı × (geçen test oranı × test ağırlığı + karmaşıklık uyumu × karmaşıklık ağırlığı)`. Bütün testleri geçen kod "doğru" sayılıyor, karmaşıklık sadece puanı etkiliyor.
- Sınav puanı 100'lük ölçeğe normalize ediliyor.

## 7. Raporlama ve analiz
- **Raporlama ve Analiz** ekranında tüm sınavlar listeleniyor. Sınav seçilince **Genel Bakış**, **Öğrenci Sonuçları** ve **Soru Analizi** sekmeleri açılıyor.
- Genel bakış: teslim ve katılımcı sayısı, sınıf ortalaması, başarı oranı (eşik 50), en yüksek ve en düşük puan, puan dağılımı.
- Öğrenci sonuçları: öğrenci seçilince soru soru cevap, doğru cevap ve puan gösteriliyor. C sorularında öğrencinin kodu, her testin girdisi, beklenen çıktısı ve programın çıktısı, zaman ve bellek tahmini, puan dökümü (ör. "testler (%80) 16 + karmaşıklık (%20) 12 = 28 / 60") görünüyor.
- Soru analizi: soru bazında doğru yüzdesi. **Sınıf düzeyinde karmaşıklık özeti** de burada: kod gönderen ve derlenen öğrenci sayısı, ortalama test başarısı, beklenen zaman/bellek karmaşıklığına uyan öğrenci oranı, tahmini zaman dağılımı. Altında öğrenci bazında derleme, test ve karmaşıklık satırları var.
- **Excel (.xlsx):** Sınav Sonuçları, Sınıf Karmaşıklık Özeti, C Kod Analizi ve Cevap Ayrıntıları sayfaları. **PDF:** sınav özeti, sonuç tablosu, sınıf karmaşıklık özeti ve C kod değerlendirmeleri. Dosyalar Masaüstüne kaydediliyor.
- **Sonuçları Yayınla:** Öğrenci puanını ancak yayınlandıktan sonra görüyor. Yayınlanmamış sınavlar öğrencide "Değerlendiriliyor" olarak listeleniyor.
- Öğrenci **Sınav Sonuçlarım** sekmesinde yayınlanmış bir sınavı seçince soru soru kendi cevabını, doğru cevabı ve C testlerinin sonucunu görüyor. Sunucu, sonuç yayınlanmadan ayrıntı göndermiyor. Gizli testlerin girdisi öğrenciye gösterilmiyor.

## 8. Loglar ve veri
- Her teslim `logs/sinav_loglari.txt` dosyasına öğrenci, sınav, tarih ve saat ve puanla yazılıyor. Eğitmen bu dosyayı **Sınav Logları** ekranında görüyor.
- `system.db` ve `logs/` kullanıcı klasöründe sabit bir yerde tutuluyor: Windows'ta `%LOCALAPPDATA%\LabYonetimSistemi`, macOS'ta `~/Library/Application Support/LabYonetimSistemi`, Linux'ta `~/.local/share/LabYonetimSistemi`. Eski konumdaki dosyalar ilk açılışta bir kez kopyalanıyor.
- Veritabanı şeması açılışta veri silinmeden güncelleniyor (eksik tablo ve kolonlar ekleniyor).

## 9. Test edilenler
- Ağ akışı uçtan uca (giriş, soru alma, kod çalıştırma, teslim, yayınlama, öğrenci cevap ayrıntısı) gerçek TCP bağlantısıyla test edildi.
- C değerlendirmesi gerçek Docker ve `gcc:14` ile test edildi: doğru ve yanlış çıktı, derleme hatası, link hatası, uyarı, segfault, sıfıra bölme, abort, sıfır dışı çıkış kodu, O(1)/O(n)/O(n²) örnekleri.
- Aynı anda gelen 3 teslimin tek sonuç olarak kaydedildiği doğrulandı.
- Eğitmen ve öğrenci ekranları Avalonia Headless ile otomatik arayüz testinden geçirildi.
- Excel ve PDF çıktılarının oluştuğu ve içerikleri kontrol edildi.

## 10. Bilinen sınırlamalar
- Öğrenci girişi öğrencinin kendi bilgisayarındaki veritabanında yapılıyor, öğretmen sunucusu öğrenciyi ad-soyadıyla tanıyor. Başka bir bilgisayara geçen öğrencinin orada yeniden kayıt olması gerekiyor.
- Karmaşıklık tahmini deneyseldir ve ölçüm yapılan bilgisayarın yüküne bağlıdır. Güvenilir sonuç için büyük ve birbirinden uzak N değerleri kullanılmalıdır.
- Docker izolasyonu ek koruma sağlar, mutlak güvenlik garantisi değildir. Kurumsal kullanımda ayrı bir değerlendirme makinesi önerilir.
