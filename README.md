# Lab Yönetim Sistemi

**Yerel ağda çalışan masaüstü sınav uygulaması: C kodu değerlendirme, karmaşıklık analizi ve raporlama**

Lab Yönetim Sistemi, bilgisayar laboratuvarında yapılan sınavlar için geliştirilmiş bir masaüstü uygulamasıdır. Eğitmen bilgisayarı sunucu olur. Öğrenciler aynı yerel ağdaki kendi bilgisayarlarından sınava girer. Çoktan seçmeli ve klasik soruların yanında C programlama soruları da sorulabilir. Öğrenci kodları eğitmen bilgisayarında, izole bir Docker konteynerinde derlenir ve test edilir. Sistem kodun zaman ve bellek karmaşıklığını ölçerek tahmin eder, sonuçları sınıf ve öğrenci bazında raporlar.

> Yazılım Geliştirme I, 2026–2027 Güz dönemi final projesi.
> Ekip: Melihcan Tokdemir, Dilanur Özcan, Zeynep Başbaz, Feyza Yıldız

---

## İçindekiler
- [Özellikler](#özellikler)
- [Teknolojiler](#teknolojiler)
- [Gereksinimler](#gereksinimler)
- [Kurulum ve Çalıştırma](#kurulum-ve-çalıştırma)
- [Kullanım](#kullanım)
- [C Sorusu Hazırlama](#c-sorusu-hazırlama)
- [Puanlama ve Karmaşıklık Analizi](#puanlama-ve-karmaşıklık-analizi)
- [Veri ve Log Dosyaları](#veri-ve-log-dosyaları)
- [Proje Yapısı](#proje-yapısı)
- [Sorun Giderme](#sorun-giderme)
- [Bilinen Sınırlamalar](#bilinen-sınırlamalar)

---

## Özellikler

### Eğitmen
- **Rol tabanlı giriş.** Parolalar PBKDF2-SHA256 ile saklanır. Eğitmen ve öğrenci kendi parolasını değiştirebilir, eğitmen yeni eğitmen hesabı ekleyebilir.
- **Soru bankası.** Çoktan seçmeli, klasik ve C programlama soruları eklenir. Her sorunun puanı ayrı belirlenir.
- **Sınav oluşturma.** Soru bankasından soru seçilir, süre belirlenir (1–600 dk), sınav yayınlanır. Yayındaki sınav kapatılabilir ya da silinebilir.
- **Canlı öğrenci listesi.** Bağlı öğrenciler ve sınavdaki durumları anlık görünür.
- **Otomatik puanlama.** Test ve klasik sorular cevap anahtarına göre, C soruları test senaryoları ve karmaşıklığa göre puanlanır.
- **Raporlama ve analiz:**
  - Sınav başına katılımcı, sınıf ortalaması, başarı oranı, en yüksek ve en düşük puan, puan dağılımı
  - Soru bazında doğru yüzdesi
  - Öğrenci seçildiğinde soru soru cevaplar: öğrencinin yazdığı C kodu, her testin girdisi, beklenen çıktısı ve programın çıktısı, karmaşıklık tahmini, puanın nasıl hesaplandığı
  - **Sınıf düzeyinde karmaşıklık özeti:** kaç öğrencinin kodu derlendi, ortalama test başarısı, beklenen zaman/bellek karmaşıklığına uyan öğrenci oranı, tahmin dağılımı
  - **Excel (.xlsx)** ve **PDF** dışa aktarım
- **Sonuç yayınlama.** Öğrenci puanını ve cevap ayrıntılarını ancak eğitmen sonuçları yayınladıktan sonra görür.
- **Sınav logları.** Her teslimin tarih ve saati log dosyasına yazılır ve eğitmen ekranında listelenir.

### Öğrenci
- Öğretmen sunucusunu **otomatik tarama** (UDP yayını, engelliyse TCP ile alt ağ taraması) ya da **IP ile bağlanma** (`192.168.1.25` veya `192.168.1.25:5050`)
- Sunucu tarafında tutulan sınav süresi. Uygulama kapanırsa kalan süreyle kaldığı yerden devam edilebilir, süre dolunca otomatik teslim yapılır.
- **C kod editörü:**
  - **Canlı derleme:** yazmayı 2 saniye bırakınca kod derlenir, gcc hata ve uyarıları satır numarasıyla gösterilir
  - **Derle ve Test Et:** testlerin her biri için GEÇTİ/KALDI. Çalışma hataları adıyla bildirilir: segmentation fault, sıfıra bölme (SIGFPE), abort, zaman sınırı, bellek sınırı.
  - Puan ve karmaşıklık teslimden önce gösterilmez
- **Sınav Sonuçlarım:** yayınlanan sınavlarda soru soru kendi cevabı, doğru cevap, C testlerinin sonucu ve puan dökümü (gizli testlerin girdisi gösterilmez)

---

## Teknolojiler
| Alan | Kullanılan |
|---|---|
| Dil / Platform | C#, .NET 10 |
| Arayüz | Avalonia UI 12 (Windows, macOS, Linux) |
| Veritabanı | SQLite (Microsoft.Data.Sqlite) |
| Ağ | TCP üzerinden satır bazlı JSON protokolü, UDP keşif (port 5001) |
| Kod çalıştırma | Docker, `gcc:14` imajı |
| Raporlama | ClosedXML (Excel), QuestPDF (PDF) |

---

## Gereksinimler

| | Eğitmen bilgisayarı | Öğrenci bilgisayarı |
|---|---|---|
| .NET 10 SDK (10.0.100 veya üstü) | Gerekli | Gerekli |
| Docker Desktop (Linux container modu) | Gerekli (C soruları için) | Gerekmez |
| Ağ | Öğrencilerle aynı yerel ağ | Eğitmenle aynı yerel ağ |

---

## Kurulum ve Çalıştırma

### 1. Projeyi indirin
```bash
git clone https://github.com/MelihCan45/Lab-Yonetim-Sistemi.git
cd Lab-Yonetim-Sistemi
```

### 2. Eğitmen bilgisayarında Docker'ı hazırlayın (bir kez)
1. Docker Desktop'ı kurup açın.
2. Derleyici imajını indirin:
   ```bash
   docker pull gcc:14
   ```

### 3. Uygulamayı çalıştırın
```bash
cd src/App
dotnet restore
dotnet run
```

İlk açılışta veritabanı kendiliğinden oluşturulur. Varsayılan hesaplar:

| Rol | Kullanıcı adı | Parola |
|---|---|---|
| Eğitmen | `ogretmen` | `123456` |
| Öğrenci | `ogrenci1` | `123456` |

Öğrenciler giriş ekranındaki **Kayıt Ol** ile kendi hesaplarını oluşturabilir. Teslimden ya da demodan önce varsayılan parolaları değiştirin.

---

## Kullanım

### Eğitmen
1. `ogretmen` hesabıyla giriş yapın. Sunucu otomatik başlar, üst bilgide **LAN IP ve port** görünür (ör. `172.20.10.2:5000`).
2. **Soru Ekle** ekranından soruları ekleyin.
3. **Sınav Oluştur** ekranında soruları seçin, süreyi girin ve **Yayınla**'ya basın.
4. Sınav sırasında **Aktif Öğrenciler** ekranından kimin bağlı olduğunu izleyin.
5. Sınav bitince **Raporlama ve Analiz** ekranında sınavı seçin. **Sonuçları Yayınla** ile sonuçları öğrencilere açın, Excel ya da PDF raporu alın.

### Öğrenci
1. Kendi hesabınızla giriş yapın.
2. **Sunucuları Tara**'ya basın ya da eğitmen ekranındaki IP'yi yazıp **Bağlan**'a basın.
3. **Aktif Sınavlar** listesinden sınava girin, soruları cevaplayın, C sorularında kodu derleyip test edin.
4. **Sınavı Bitir ve Gönder** ile teslim edin.
5. Sonuçlar yayınlanınca **Sınav Sonuçlarım** sekmesinde puanınızı ve cevaplarınızı görün.

---

## C Sorusu Hazırlama
**Soru Ekle** ekranında türü **C Programlama** seçin:
- **Beklenen zaman/bellek karmaşıklığı**, ör. `O(n)` / `O(1)`
- **Zaman sınırı** (saniye) ve **bellek sınırı** (MB)
- **Puan ağırlıkları:** test başarısı % + karmaşıklık % = 100 (ör. 80 / 20)
- **Test girdileri ve beklenen çıktılar:** her satır bir test. Çok satırlı testler boş satırla ayrılır.

Örnek, 1'den N'ye kadar toplam (O(n)):

| Test girdisi | Beklenen çıktı |
|---|---|
| `5` | `15` |
| `1000000` | `500000500000` |
| `10000000` | `50000005000000` |
| `100000000` | `5000000050000000` |

> **Karmaşıklık ölçümü için büyük N gerekir.** Her testin ilk sayısı N kabul edilir. En az üç farklı ve büyük N kullanın, ör. O(n) için `1000000 / 10000000 / 100000000`, O(n²) için `1000 / 10000 / 30000`. Küçük girdilerde süre ölçülemez. O durumda karmaşıklık puanlamaya katılmaz ve puanın tamamı testlerden verilir.

Ayrıntılar: [`src/App/CODING_QUESTION_SETUP.md`](src/App/CODING_QUESTION_SETUP.md)

---

## Puanlama ve Karmaşıklık Analizi
- **Test ve klasik sorular:** Cevap anahtarıyla eşleşirse sorunun puanının tamamı verilir. Klasik soruda birebir ya da boşluksuz eşleşme veya cevabın anahtar ifadeyi bütün olarak içermesi doğru sayılır.
- **C soruları:**
  `puan = soru puanı × (geçen test oranı × test ağırlığı + karmaşıklık uyumu × karmaşıklık ağırlığı)`
  Bütün testleri geçen kod "doğru" sayılır. Karmaşıklık sadece puanı etkiler.
- **Ölçüm yöntemi:** Kod `-O0` ile derlenir. Her test ayrı konteynerde çalışır, süre ve tepe bellek `wait4/getrusage` ile ölçülür. Kısa süren çalıştırmalar 3 kez tekrarlanır ve en kısa süre alınır. Boş bir programın açılış maliyeti ölçümlerden çıkarılır.
- **Sınıflandırma:** log(süre) ile log(N) arasındaki eğime göre O(1), O(log n), O(n), O(n log n), O(n²), O(n³) veya O(2ⁿ) seçilir. Gürültü seviyesinin altında kalan ölçümler analize alınmaz. O(n) ile O(n log n) ve O(1) ile O(log n) ölçerek güvenilir biçimde ayrılamadığı için bu çiftler uyumlu sayılır.
- Karmaşıklık **deneysel bir tahmindir**, matematiksel bir ispat değildir.

---

## Veri ve Log Dosyaları
Her bilgisayarın kendi veritabanı vardır. Sınavlar, sonuçlar ve loglar eğitmen bilgisayarında toplanır.

| İşletim sistemi | Konum |
|---|---|
| Windows | `%LOCALAPPDATA%\LabYonetimSistemi\` |
| macOS | `~/Library/Application Support/LabYonetimSistemi/` |
| Linux | `~/.local/share/LabYonetimSistemi/` |

- `system.db` dosyası SQLite veritabanıdır (kullanıcılar, sorular, sınavlar, sonuçlar, kod değerlendirmeleri).
- `logs/sinav_loglari.txt` dosyası teslim logudur (öğrenci, sınav, tarih ve saat, puan).
- Excel ve PDF raporları Masaüstüne kaydedilir.

---

## Proje Yapısı
```
Lab-Yonetim-Sistemi/
├── src/App/
│   ├── Database/      # SQLite şeması, otomatik şema geçişleri
│   ├── Models/        # Soru, sınav, sonuç, kod değerlendirme modelleri
│   ├── Services/      # Ağ (sunucu/istemci), puanlama, kod çalıştırma, raporlama, log, kimlik doğrulama
│   ├── Views/         # Giriş, kayıt, eğitmen ve öğrenci ekranları (Avalonia AXAML)
│   └── CODING_QUESTION_SETUP.md
├── GELISTIRME_NOTLARI.md
├── global.json        # .NET SDK sürümü (10.0.100, latestFeature)
└── README.md
```

---

## Sorun Giderme
| Sorun | Çözüm |
|---|---|
| "Sunucuları Tara" öğretmeni bulamıyor | Bazı Wi-Fi ağları ve hotspotlar yayın ve tarama trafiğini engeller. Eğitmen ekranındaki IP'yi yazıp **Bağlan**'a basın. |
| IP ile de bağlanmıyor | İki bilgisayar aynı ağda mı kontrol edin. Windows Güvenlik Duvarı uygulamanın "Özel ağ" izni istediğinde izin verin. |
| C kodu "Docker Desktop açık olmalı" diyor | Eğitmen bilgisayarında Docker Desktop'ı açın, sonra `docker pull gcc:14` komutunu çalıştırın. |
| Tüm testler kalıyor ama çıktı doğru | Programın `main` fonksiyonundan `0` döndürdüğünden ve fazladan yazı yazdırmadığından emin olun. |
| Karmaşıklık "ölçülemedi" | Test girdilerine büyük N değerleri ekleyin (yukarıya bakın). |
| Sunucu 5000 portunda açılmıyor | macOS'ta AirPlay Alıcısı 5000'i kullanır. Uygulama 5050 ve 5100'ü dener. Öğrenci `IP:port` yazarak bağlanabilir. |

---

## Bilinen Sınırlamalar
- Öğrenci girişi öğrencinin kendi bilgisayarındaki veritabanında yapılır. Sunucu öğrenciyi ad-soyadıyla tanır, aynı ad-soyadla iki farklı hesabın aynı sınava girmesini engeller. Başka bir bilgisayara geçen öğrencinin orada yeniden kayıt olması gerekir.
- Docker izolasyonu (ağ kapalı, bellek/CPU/süreç sınırı, salt okunur dosya sistemi) sınav ortamı için ek koruma sağlar, ama mutlak güvenlik garantisi değildir.
- Karmaşıklık tahmini, ölçüm yapılan bilgisayarın yüküne bağlıdır. Ağır yük altında sonuçlar oynayabilir.

## Lisans
[LICENSE](LICENSE) dosyasına bakın.
