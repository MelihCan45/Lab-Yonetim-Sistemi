# C Programlama Sorusu ve Kod Değerlendirme Altyapısı

Öğretmen panelinde `C Programlama` soru türü, test senaryoları ve kaynak sınırları desteklenir. Öğrenci sınav ekranında C editörü ve öğretmen sunucusunda güvenli Docker derleme/test akışı bulunur.

## Öğretmen tarafı
- Beklenen zaman karmaşıklığı seçimi
- Beklenen bellek karmaşıklığı seçimi
- Saniye ve MB cinsinden kaynak limitleri
- Her satırda bir test girdisi ve karşılık gelen beklenen çıktı
- Soru, ayarlar ve test caselerinin SQLite transaction ile birlikte kaydedilmesi

## Veritabanı
- `CodingQuestionSettings`: karmaşıklık beklentileri ve limitler
- `CodingTestCases`: test girdileri, beklenen çıktılar ve gizli test işareti

## Test senaryosu girişi
Öğretmen ekranında girdi ve çıktı satırları aynı sayıda olmalıdır. Örneğin:

Girdiler:
```text
5
10
20
```

Beklenen çıktılar:
```text
15
55
210
```

Her satır bir test senaryosunu temsil eder. Bu sürümde testler varsayılan olarak gizli kaydedilir.

## Güvenlik notu
Kaynak sınırları veritabanında saklanır ve değerlendirme sırasında Docker konteynerinde uygulanır. Docker bulunmadığında kod ana bilgisayarda çalıştırılmaz.


## C kodunun derlenmesi ve değerlendirilmesi
- Öğrenci, sınav içindeki C editörüne kaynak kodunu yazar ve **Kodu Derle ve Test Et** düğmesine basar.
- İstek LAN üzerinden öğretmen uygulamasına gider; öğretmen sunucusu sınav katılımını ve soru-sınav ilişkisini doğrular.
- Kod `gcc:14` Docker konteynerinde derlenir. Her test ayrı, ağsız, CPU/bellek/süre/süreç sınırları olan konteyner çalıştırmasında yürütülür.
- Gizli testlerin beklenen çıktıları istemciye gönderilmez. Öğrenci yalnızca testin geçip kalma bilgisini görür.
- Derleme çıktısı, test sonuçları, çalışma süresi ve tepe bellek kullanımı veritabanına kaydedilir.
- Karmaşıklık sınıfları test girdilerinin boyutlarına göre deneysel olarak tahmin edilir. Güvenilir tahmin için ilk girdi değeri N olan en az üç farklı N test senaryosu ekleyin (ör. 100, 1000, 5000). Tahmin, genel bir statik analiz değildir.
- Docker yoksa kod çalıştırılmaz; güvenlik amacıyla yerel `gcc` veya shell fallback kullanılmaz.
