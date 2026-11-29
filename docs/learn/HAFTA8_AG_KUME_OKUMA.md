# Ağ betimlemesi ve pozitif kümeleri okuma rehberi (Hafta 8)

Hafta 7'de sinyalleri ölçtük. Hafta 8'de iki yeni soru var: (1) SPK pozitifleri belirli ağlarda toplanıyor mu, kontrol gruplarından farklı mı? (2) Pozitifler arasında "aynı operatör" bağları var mı ve bu bağlar ayar ile test arasında bir sızıntı yaratıyor mu? Kadircan, bu rehberin amacı bu kodun her satırını mülakatta anlatabilmen.

Nasıl çalışacaksın:

1. Bölüm 1'i oku. "Betimleme tespit değildir" ve "aynı ağ, aynı sahip değildir" fikirleri oturmadan koda geçme.
2. Bölüm 2'deki tabloları sırayla izle. Dosyayı aç, satırı oku, soruyu **koda bakmadan** cevapla.
3. Bölüm 3'teki elle hesaplama alıştırmalarını kâğıtta çöz.
4. Bölüm 4'te bilinen sınırları ve kodda açık noktaları oku.
5. Bölüm 5'teki sınama sorularını cevaplara bakmadan cevapla. Cevaplar en altta.

Satır numaraları 2026-11-29 tarihli main koduna göre (49636f9 ve eb0389a commit'leri dahil). Kod değişirse fonksiyon adıyla ara. Önce [HAFTA7_SINYAL_OKUMA.md](HAFTA7_SINYAL_OKUMA.md) bitmiş olmalı: `AsOfView`, `DayGrid`, küçük hücre kuralı, tümleyen kuralı ve `Splitter` burada bilindiği varsayılıyor.

Ön okuma: [DECISIONS.md](../DECISIONS.md) içindeki şu kayıtlar: Hafta 8 ağ betimlemesi tablosu, "2026-11-24: Karardan sonraki ağ durumu ayrı bölümde", "2026-11-25: Küme kararları", "2026-11-29: Karardan sonraki ağ bölümü, duyarlılık satırı ve dört küçük düzeltme". [KONTROL_GRUBU_YONTEMI.md](../research/KONTROL_GRUBU_YONTEMI.md) 7.5 (küme kenarları).

---

## 1. Büyük resim

**Betimleme, tespit değildir.** `net-describe` komutu eşik seçmez, alarm vermez, yanlış alarm oranı hesaplamaz. Yalnızca "o gün bilinen ağ durumu"nu gruplara göre sayar. Bir pozitif grubunun %30'unun NXDOMAIN olması, NXDOMAIN'in bir sinyal olduğu anlamına gelmez. Bu yüzden çıktının başında bunu açıkça yazıyor ([NetworkCommands.cs:66–67](../../src/Fraud.Collectors/Evaluation/NetworkCommands.cs)).

**Gelecek sızıntısı burada da tehlike.** DNS, RIPEstat ve InternetDB'nin geçmişi yok. Bugün sorduğumuz DNS cevabını Ocak'taki bir karara uygularsak, bugünkü durumu (belki engel sonrası durumu) geçmişe yapıştırmış oluruz. Kural sinyallerdekiyle aynı: Her birim yalnızca referans gününden önce sorgulanmış kaydı görür. Ölçüm 2026-11-13'te başladığı için bugün pozitiflerin büyük kısmının karardan önce hiç DNS kaydı yok. Sonuç büyük olasılıkla boş ya da küçük hücre çıkacak. Bu bir hata değil, dürüst bir sonuç.

**Karardan sonraki durum ayrı ve etiketli.** Kararın ardından ölçülen durum ilginç ama tehlikeli bir veridir: Engel kararının kendisi DNS cevabını değiştirmiş olabilir. Bu yüzden ayrı bir bölümde, "sinyal değil, yalnızca betimleme" başlığıyla, sinyal tablolarından ayrı yazılıyor.

**Aynı ağ, aynı sahip değildir.** Binlerce ilgisiz site aynı CDN IP'sini paylaşır. CDN üzerinden "aynı ağ" bağı kursaydık neredeyse her şey tek kümeye düşerdi. Bu yüzden CDN/bulut IP'si hiçbir zaman küme bağı kurmaz. ASN'i bilinmeyen IP de bağ kurmaz, çünkü CDN olup olmadığını bilmiyoruz.

**Grup sızıntısı.** Bölme zamana göre: ayar 2026/1–18, test 2026/20–77. Ama aynı operatör hem Ocak'ta hem Haziran'da site açtıysa, ayarda öğrendiğimiz şey testte "aynı operatörü tanımak" olabilir. Bu, testin bağımsız olmadığı demek. Kümeler bölmeye verilmedi (bölme değişmedi). Bunun yerine raporda bir **duyarlılık satırı** var: Recall bir kez bütün test pozitifleriyle, bir kez de ayardaki bir pozitifle aynı kümeye düşenler çıkarılarak yazılıyor.

---

## 2. Okuma sırası

### 2.1 Ham ağ kayıtları: `NetworkFacts.cs`

| Yer | Soru |
|---|---|
| [NetworkFacts.cs:5–24](../../src/Fraud.Evaluation/Network/NetworkFacts.cs) | `DnsFact` neleri taşıyor? Neden alan adı yok, yalnızca opak birim kimliği? `QueriedAt` neden "bilinme anı"? |
| NetworkFacts.cs:12–15 | NS sağlayıcısı neden hiçbir çıktıya yazılmıyor? (İpucu: NS sunucusu sitenin kendi adının altında olabilir.) |
| NetworkFacts.cs:26–31 | `IpAsnFact` yalnızca **başarılı** RIPEstat kaydı. `CdnOrCloud` neden iki kaynağın VEYA'sı (Bölüm 2.8)? |
| NetworkFacts.cs:33–35 | `PortFact.Listed`: `true` = InternetDB'de kayıt var (200), `false` = "bilgi yok" (404). Hata satırı neden buraya hiç gelmiyor? |
| NetworkFacts.cs:37–50 | `Locations`, `IpAsnErrors`, `PortErrors` neden ayrı tutuluyor? (Kullanılmayan hata satırları "kayıt yok" sayılmasın, ama sayıları raporda görünsün.) |

### 2.2 Görünüm anı ve DNS sonucu: `NetworkProfile.cs`, sinyal bölümü

| Yer | Soru |
|---|---|
| [NetworkProfile.cs:8–34](../../src/Fraud.Evaluation/Network/NetworkProfile.cs) | **`DnsState` sırası.** Resolves (1) < BlockMarker (2) < NxDomain (3) < NoData (4) < ServerFailure (5) < OtherError (6). Aynı gün birden çok cevap varsa en küçük sayı kazanır. Neden gerçek bir cevap hatadan önce geliyor? Neden hata hiçbir zaman "kayıt yok" gibi yazılmıyor? |
| NetworkProfile.cs:20–21 | Engel işareti neden "barındırma bilgisi değildir"? |
| NetworkProfile.cs:36–41 | `IpView` içindeki `null`'lar ne demek? `CdnOrCloud == null` ile `false` arasındaki fark ne? |
| NetworkProfile.cs:48–58 | Sınıf yorumundaki üç kuralı söyle: görünüm anı, hangi gün, IP'nin ASN ve port kaydı. |
| NetworkProfile.cs:76–85 | **`AsOf`.** Kural neden burada yeniden yazılmıyor da `AsOfView.Create(birim, referans − 1 tik)`'ten alınıyor? İki yerde ayrı yazılsaydı ne bozulabilirdi? |
| NetworkProfile.cs:87–92 | **`ProfileOf`.** Alt sınır `MinValue`, üst sınır görünüm anı, pencere yok. |
| NetworkProfile.cs:161–191 | **`Build`, ortak çekirdek.** Aralıktaki kayıtlar (:163–165) → son ölçüm günü (:171–173) → A/AAAA sonuçlarının en küçüğü (:175–176) → IP'ler yalnızca `Resolves` cevaplardan (:177–183) → NS yalnızca çözülen NS cevaplarından (:184–189). Eski günlerin IP'leri neden eklenmiyor? |
| NetworkProfile.cs:193–204 | **`StateOf`.** Sonuç türünden doğrudan çıkıyor, yorum yok. `Success` + engel işareti neden `BlockMarker`? Hata türlerinden yalnızca SERVFAIL neden ayrı? |
| NetworkProfile.cs:206–215 | **`BlockOf`.** IPv4 için ilk 3 bayt (/24), IPv6 için ilk 6 bayt (/48). Önek `v4:` / `v6:` neden var? (İki ailenin anahtarları karışmasın.) |
| NetworkProfile.cs:217–223 | **`ViewOf`.** Aynı IP için aralıktaki **en son** RIPEstat ve InternetDB kaydı. Üst sınırdan sonraki kayıt hiç okunmuyor. Karardan sonra sorgulanmış bir RIPEstat kaydı varsa IP ne olur? ([NetworkAnalysisTests.cs:137–154](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs): ASN bilinmiyor sayılır.) |
| [NetworkAnalysisTests.cs:169–187](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs) | Eski günde bir IP, son günde NXDOMAIN ve SERVFAIL var. Sonuç neden NXDOMAIN ve IP listesi neden boş? |

### 2.3 Karardan sonraki ortak 7 günlük pencere

| Yer | Soru |
|---|---|
| [NetworkProfile.cs:94–101](../../src/Fraud.Evaluation/Network/NetworkProfile.cs) | **`AfterWindowDays = 7`.** Neden 7? (InternetDB haftalık. Ağ servisi bazı günler durur. Sayı sonuç görülmeden yazıldı.) |
| NetworkProfile.cs:103–123 | **`CommonAfterWindow`.** Verideki, değerlendirme anından önceki son DoH ölçüm gününde biten 7 günlük UTC aralığı. Ölçüm yoksa `null`. Neden **ortak** pencere? Birim başına "karardan sonraki ilk ölçüm" seçilseydi fark neden takvimden gelebilirdi (:108–111)? |
| NetworkProfile.cs:125–137 | **`AfterFrom`.** Referans gününün ertesi TR günü başı. Karar günü neden hiçbir bölüme girmiyor? (Bülten gün içinde yayımlanır, o günkü ölçüm engelden önce de sonra da olabilir. Sinyal bölümü de o günü görmez.) |
| NetworkProfile.cs:139–153 | **`ProfileAfter`.** DNS: `AfterFrom` ile `Until` arasında ve UTC günü pencere içinde. ASN ve port: aynı IP için `AfterFrom` ile `Until` arasındaki en son kayıt, pencereyle sınırlanmıyor. Neden? Bunun bedeli ne? (Bölüm 4.1.) |
| NetworkProfile.cs:226–231 | `AfterWindow` iki ucu da dahil eden bir aralık. `Contains` neden `>=` ve `<=`? |
| [AfterAndSensitivityTests.cs:32, :51, :62, :79](../../tests/Fraud.Evaluation.Tests/AfterAndSensitivityTests.cs) | Dört test: karar günü atlanıyor ve pencerenin son günü kullanılıyor; yalnızca karar gününde ölçüm varsa "sonra" profili yok; pencere bütün gruplar için ortak ve eski ölçümler dışarıda kalıyor; değerlendirme anından sonraki kayıt hiç okunmuyor. |

### 2.4 Grup betimlemesi: `NetworkDescription.cs`

| Yer | Soru |
|---|---|
| [NetworkDescription.cs:42–59](../../src/Fraud.Evaluation/Network/NetworkDescription.cs) | Sınıf yorumundaki beş başlık: tespit değil, taban, küçük hücre, aralık, ASN. Her birini tek cümleyle söyle. |
| NetworkDescription.cs:47–49 | **Tek taban kuralı.** Her oranın paydası aynı: görünüm anında DNS kaydı bilinen birimler (adres dönmeyenler dahil). İç içe paydalar neden tehlikeli? "41 bankanın 40'ı çözülüyor" örneğinde ne olurdu? |
| NetworkDescription.cs:51–54 | Gizlenen bir hücre neden öteki satırlardan çıkarma yapılarak bulunamıyor? (Hiç yazılmayan bir "diğer" hücresi her zaman var.) Neden yalnızca port satırları iç içe? |
| NetworkDescription.cs:57–58 | ASN numarası ne zaman yazılıyor? Kontrol grubunda neden hiç yazılmıyor (Kural 4)? |
| NetworkDescription.cs:62–66 | `TopK = 3` ve web portları (80, 443). Neden önceden yazıldı? |
| NetworkDescription.cs:68–90 | **`Compute` ve `seedScope`.** Referansı olmayan ve pozitife bağlı (E05) birimler neden ana satırlara girmiyor (:78–79)? `seedScope` sinyal bölümünde neden boş, "sonra" bölümünde neden `"after|"`? |
| NetworkDescription.cs:93–97 | `Label`: Pozitiflerde alt grup ayrılmıyor. Kontrolde "grup / alt grup". |
| NetworkDescription.cs:99–133 | **`Concentrate` ve HHI.** Her birim toplam 1 ağırlık taşıyor. Birden çok ağı varsa ağırlığı eşit bölünüyor. Pay = ağırlık / n, HHI = Σ pay². Neden çok IP'li bir site tek başına bir ağı "büyük" gösteremiyor? Elle örnek Bölüm 3, B2. |
| NetworkDescription.cs:135–151 | `Row`: tohum anahtarı (:139), taban (:146–148), "yeterli örnek yok" (:150–151). G2 kuralı burada da neden uygulanıyor? |
| NetworkDescription.cs:153–155 | İç içe port zinciri: CDN dışı IP'si olan → InternetDB cevabı bilinen → InternetDB'de kaydı olan. Neden yalnızca CDN dışı IP'ler? (CDN IP'sindeki portlar sitenin değil CDN'indir.) |
| NetworkDescription.cs:157–169 | Ortak ASN listesi: yalnızca pozitiflerde, "yeterli örnek yok" değilse ve küçük hücre değilse. |
| NetworkDescription.cs:171–185 | Satırlar: NXDOMAIN, SERVFAIL, NS bilinen, NS yoğunlaşması, yalnız CDN, CDN dışı, iki ASN yoğunlaşması, ortak ASN, port satırları. "Yalnız CDN" tanımı (:178) neden "ASN'si bilinen en az bir IP var ve hiçbiri CDN dışı değil"? |
| NetworkDescription.cs:191–209 | `RateOf`: 10'dan az birimde oran yok. Aralık küme düzeyinde, pozitifte ayrıca bülten düzeyinde. Tohum `config.Seed + "|network|" + key` (:203). Aynı veri neden her zaman aynı aralığı verir? |
| NetworkDescription.cs:211–260 | **`ToText`.** Birim ve taban kapsama sayıları, yalnızca 5'ten küçükse gizleniyor (:220–223). "Yeterli örnek yok" grupta ağ oranı yok (:224–228). |
| NetworkDescription.cs:233–240 | **Çıkarım kapıları (1): pay satırı.** NS yoğunlaşması yalnızca "NS bilinen" satırı küçük hücre değilse. ASN yoğunlaşması (bütün IP'ler) yalnızca "yalnız CDN" **ve** "CDN dışında" ikisi de küçük hücre değilse (:237–238). Neden ikisi birden? (ASN'si bilinen birim = ikisinin toplamı. Biri gizliyken bu payda öbürünü geri verirdi.) |
| NetworkDescription.cs:250–256 | **Çıkarım kapıları (2): port zinciri.** Üst satır küçük hücreyse alt satır "-" yazılıyor. |
| NetworkDescription.cs:268–299 | **Çıkarım kapıları (3): yoğunlaşma satırı.** Dört kapı: payda satırı küçük hücre değil (:277), veri var (:281), en az `minCount` birim **ve** en az 5 farklı ağ (:285), en büyük k ağın birim karşılığı ve tümleyeni en az 5 (:291). Neden 2–4 ağda HHI yazılmıyor? (Ağ başına sayıyı geri hesaplatabilirdi.) |
| NetworkDescription.cs:303–314 | `Limits`: Her satırın yanına yazılan veri sınırı. `Dns` ile `DnsAfter` farkı ne? |
| [NetworkAnalysisTests.cs:191–202](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs) | HHI elle örneği: 0,46875. |
| NetworkAnalysisTests.cs:204–312 | Küçük hücre testleri: küçük gruplarda kesin sayı ve ASN yok; ASN yalnızca pozitiflerde ve sayı ile tümleyen en az 5 iken; port satırları üst satır küçükken gizli; yoğunlaşma, paydası küçükken yazılmıyor; çok üyeli küme azken toplam küme sayısı gizli. |

### 2.5 Pozitif kümeleri: `PositiveClusters.cs`

| Yer | Soru |
|---|---|
| [PositiveClusters.cs:28–44](../../src/Fraud.Evaluation/Clustering/PositiveClusters.cs) | Üç kenar kuralını söyle. Görünüm kuralı ne? Belirlenimcilik nasıl sağlanıyor? |
| PositiveClusters.cs:47–51 | `MinStemLength = 5`. Neden marka listesindeki sınırla aynı sayı? |
| PositiveClusters.cs:53–66 | **`NameStem`.** Soldaki etiket → `Fold` (punycode, Türkçe harf, küçük harf) → rakamlar atılır → uçtaki tireler atılır → en az 5 karakter. Benzerlik değil, **birebir eşitlik**. `borsa-24` → `borsa`, `1234` → `null`. Neden rakamdan ibaret bir ad boş gövde verip hiçbir şeyi bağlamamalı? |
| PositiveClusters.cs:68–119 | **`Edges`.** Her pozitif için anahtarlar üretiliyor, aynı anahtarı paylaşanlar bağlanıyor. |
| PositiveClusters.cs:81–84 | Her pozitif **kendi** karar gününden önceki görünümle (`AsOfView.Create(s, referans − 1 tik, ...)`). Sinyallerle aynı kural. |
| PositiveClusters.cs:85–88 | Sertifika anahtarı: veriliş kimliği (`c-…`). Ön sertifika ile son hal aynı kimliği taşır (Hafta 7). |
| PositiveClusters.cs:90–93 | Ad gövdesi anahtarı. Ad zaman taşımaz. |
| PositiveClusters.cs:95–103 | **Ağ anahtarı.** ASN'i bilinmeyen IP (`CdnOrCloud == null`) hiç anahtar üretmiyor (:96). CDN IP'si anahtarı `|cdn` ekiyle üretiliyor (:99–101). Neden ek? (Bir taraf aynı IP'yi CDN, öteki CDN dışı görürse bağ kurulmasın.) Her IP için iki anahtar: IP'nin kendisi ve bloğu. |
| PositiveClusters.cs:106–116 | **Zincir kenarları.** Aynı anahtarı paylaşan üyeler kimliğe göre sıralanıp a–b, b–c, ... diye bağlanıyor. Bütün çiftler neden yazılmıyor? Bağlantılı bileşen için zincir neden yeterli? Not: Bu "zincir", Bölüm 2.7'deki "zincirle bağlanma" ile aynı şey değil. Burası tek bir anahtar içindeki düzen. Orada farklı anahtarlar üzerinden geçiş var. |
| PositiveClusters.cs:121–148 | **`Analyze`.** Kümeler, boyutlar, birden çok bültene yayılan kümeler, kenar türüne göre bağlanan pozitifler, CDN yüzünden bağlanmayanlar. `HeldBackByCdn` (:143–145) neden "başka hiçbir ağ kenarı olmayan" pozitifleri sayıyor? |
| PositiveClusters.cs:150–167 | **`MovedIfUsedInSplit`.** Bölme iki kez hesaplanıyor: bugünkü küme kimlikleriyle ve yeni kümelerle. Bölmesi değişen pozitif sayılıyor. Bölmenin kendisi **değiştirilmiyor**. Neden yalnızca pozitifler? (:155–156.) |
| PositiveClusters.cs:169–197 | **`SameClusterAsTuning`.** Bütün pozitifler kümeleniyor (ayar, test ve dışarıda kalanlar). Ayardaki en az bir pozitifle aynı kümeye düşen pozitiflerin kümesi dönüyor. Neden dışarıda kalan pozitifler de kümeye giriyor (:173–174)? Kural neden `Edges` ile aynı, ayrı yazılmadı (:177)? |
| PositiveClusters.cs:178–180 | **Zaman notu.** Bir test pozitifi, kendi kararından **sonra** karar verilen bir pozitif üzerinden zincirle bağlanabilir. Bu neden bir gelecek sızıntısı değil? (Bölüm 2.7 ve soru S12.) |
| PositiveClusters.cs:199–247 | **`ToText`.** Çok üyeli kümedeki pozitif (:210–212). Üst satır küçük hücreyse küme sayısı ve boyut dağılımı yazılmıyor (:213–217). Çok üyeli küme sayısı 5'ten küçükse toplam küme sayısı da yazılmıyor (:220–224). Neden? (Tek üyeli küme sayısı = pozitif − çok üyelideki pozitif. Toplam da yazılırsa çok üyeli küme sayısı çıkarmayla bulunurdu.) |
| PositiveClusters.cs:225–231 | Boyut dağılımı `CompositionText` ile: Hafta 7'deki tümleyen kuralı. |
| PositiveClusters.cs:243–245 | **"Değişir mi: evet/hayır".** Bu satır küçük hücre kuralına bilerek bir istisna. Kim onayladı, neden yalnızca pozitifler için? ([DECISIONS.md](../DECISIONS.md), 2026-11-25 madde 1.) |
| [NetworkAnalysisTests.cs:39–46](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs) | Ad gövdesi örnekleri: `fx99` neden `null`? |
| NetworkAnalysisTests.cs:50–97 | CDN IP'si hiç bağ kurmuyor, CDN dışı IP kuruyor. Aynı blok yalnızca iki IP'nin de ASN'i bilinen ve CDN dışı olduğunda bağlıyor. Aynı CDN bloğu farklı IP'lerle bile bağlamıyor. |
| NetworkAnalysisTests.cs:99–133 | Sertifika ve ad gövdesi kenarları. Birden çok bültene yayılan küme. `MovedIfUsedInSplit = 1`. Girdi sırasından bağımsızlık. |
| NetworkAnalysisTests.cs:156–167 | Karardan sonra bilinen sertifika hiç kenar üretmiyor. |

### 2.6 Birleşim-bul: `DisjointSet.cs` ve `ClusterBuilder`

| Yer | Soru |
|---|---|
| [DisjointSet.cs:3–10](../../src/Fraud.Evaluation/Splitting/DisjointSet.cs) | Birleşim-bul nedir? Kök nedir? Yol sıkıştırma sonucu değiştirir mi? |
| DisjointSet.cs:17–35 | `Find`: Önce köke kadar çık, sonra yoldaki her öğeyi doğrudan köke bağla. |
| DisjointSet.cs:37–55 | **`Union`.** Kök olarak sıralamada küçük olan seçiliyor. Neden? (Sonuç ekleme sırasından bağımsız olsun. Aynı veri her makinede aynı küme kimliklerini versin.) |
| DisjointSet.cs:58–69 | Kenar türleri. |
| DisjointSet.cs:71–72 | `ClusterEdge`: `ViaCdnOrCloud` doğruysa kenar **kullanılmaz**. |
| DisjointSet.cs:74–102 | **`ClusterBuilder.Build`.** Her birimi ekle, CDN dışı kenarları birleştir (:95), her birim için kökü döndür. Küme kimliği = kümedeki en küçük birim kimliği. CDN kenarları neden hiç üretilmemek yerine üretilip atlanıyor? (Yalnızca "CDN olmasaydı kaç bağ olurdu" sayısı için.) |

### 2.7 Duyarlılık satırı: `EvaluationRunner.cs`

Önce kararı oku ([DECISIONS.md](../DECISIONS.md), 2026-11-25 madde 2): **Kümeler bölmeye verilmez, bölme değişmez.** Neden? Zamana göre bölme (ayar 2026/1–18, test 2026/20–77) önceden kayıtlı ve onaylı. Kümeleri bölmeye vermek, sonuçlar görülmeye başladıktan sonra bölmeyi değiştirmek olurdu. Yeni kümeler, ayardaki bazı pozitifleri teste ya da testtekileri ayara taşırdı (`MovedIfUsedInSplit`). Bölme kuralını sonuç yakınken değiştirmek, kilit ilkesine ters düşer. Bunun yerine soru raporda dürüstçe soruluyor: "Ayardaki operatörler testte de varsa, recall onlar sayesinde mi yüksek?"

| Yer | Soru |
|---|---|
| [EvaluationRunner.cs:51–52](../../src/Fraud.Evaluation/Running/EvaluationRunner.cs) | `Sensitivity` özelliği. İleriye dönük testte neden yok? ([AfterAndSensitivityTests.cs:191–200](../../tests/Fraud.Evaluation.Tests/AfterAndSensitivityTests.cs)) |
| EvaluationRunner.cs:102–105 | Satır recall'un hemen altına basılıyor. |
| EvaluationRunner.cs:307–311 | `ClusterSensitivity`: çıkarılan sayı, çıkarılmış recall, ağ kenarı kullanıldı mı. |
| EvaluationRunner.cs:326–329 | `Run` artık isteğe bağlı bir `networkProfileOf` alıyor. |
| EvaluationRunner.cs:379–384 | Rapor `with { ... }` ile iki ek alanla kopyalanıyor (Hafta 7 rehberi 2.14, not 1). |
| EvaluationRunner.cs:387–409 | **`SensitivityOf`.** Eşik ve tahminler **değişmiyor** (:388). Bütün pozitifler kümeleniyor (:397–398). Ayar pozitifleri (:399). Ağ profili yoksa boş profil (:400): Ağ kenarı yok, sertifika ve ad gövdesi kenarları var. Çıkarılan test pozitifleri (:403), küçültülmüş test kümesi (:404). Kontroller neden çıkarılmıyor (:389)? Recall aynı tahminlerle ama ayrı bir tohum ekiyle (`"|sensitivity"`, :407) hesaplanıyor. Neden ayrı tohum? |
| EvaluationRunner.cs:222–255 | **`SensitivityText`, küçük hücre mantığı.** İki satır yan yana basıldığı için okuyan çıkarma yapabilir: birim farkı = çıkarılan sayı, isabet farkı = çıkarılanların isabeti. Bu yüzden ikinci satır ancak şu üçü birden küçük hücre DEĞİLSE yazılıyor (:239): çıkarılan sayı en az 5, kalan en az 5, çıkarılanların isabet hücresi (isabet ve tümleyeni) en az 5. Çıkarılanların hücresi (:238) hiçbir yerde basılmıyor, yalnızca denetim için kuruluyor. Kalan küçükse çıkarılan sayısı da "-" (:247). Neden? (Toplam test pozitifi zaten basılı.) |
| EvaluationRunner.cs:248–252 | Fark yalnızca ikinci satır yazıldıysa basılıyor. "Fark büyükse grup sızıntısıdır" cümlesi var, ama "büyük" için sayısal bir sınır **önceden yazılmadı** (:230). Bölüm 4.2, madde 1. |
| [AfterAndSensitivityTests.cs:127–152](../../tests/Fraud.Evaluation.Tests/AfterAndSensitivityTests.cs) | 10 test pozitifi ayardaki bir pozitifle aynı sertifikada. Ana sonuç neden değişmiyor (50/100)? İkinci satır neden 45/90? |
| AfterAndSensitivityTests.cs:154–167 | Yalnızca 3 test pozitifi bağlı. İkinci satır neden gizli? "/97" neden metinde olmamalı? |
| AfterAndSensitivityTests.cs:169–189 | Ortak sertifika test pozitifinin kararından **sonra** bilindiyse bağ yok. |

**Zincirle bağlanma (mülakatta sorulur).** Üç pozitif düşün: A (ayar, karar Ocak), T (test, karar Mart), L (karar Haziran). T ile A hiçbir anahtarı paylaşmıyor. Ama T, kendi kararından önce Y sertifikasını taşıyordu. L de kendi kararından önce hem Y'yi hem X'i taşıyordu. A da kendi kararından önce X'i taşıyordu. Kenarlar: T–L (Y üzerinden), L–A (X üzerinden). Birleşim-bul T'yi A'nın kümesine koyar. T, Haziran'da karar verilen L üzerinden bağlandı. Bu bir gelecek sızıntısı mı? Hayır, çünkü:

1. Her anahtar, sahibinin **kendi** karar gününden önce bilinenle üretildi. T'nin Y'yi bildiği an Mart'tan önce. Hiçbir pozitif kendi kararından sonraki bir kaydı kullanmadı.
2. Küme, bir tahmin girdisi değil. Hiçbir sinyal, eşik ya da tahmin bu kümeyi görmüyor. Küme yalnızca "bu test pozitifi ile ayardaki pozitif aynı operatöre mi ait?" sorusunun cevabı ve yalnızca duyarlılık satırında, hangi test pozitifinin **çıkarılacağını** seçmek için kullanılıyor.
3. Bu yön tutucu: Daha çok bağ, daha çok test pozitifinin çıkarılması demek. Sızıntı tahmini abartılır, küçültülmez.

Bunun için L'nin ayarda ya da testte olması gerekmiyor. Dışarıda kalan bir pozitif de köprü olabilir. Bu yüzden bütün pozitifler kümeleniyor (PositiveClusters.cs:173–174, EvaluationRunner.cs:397).

### 2.8 Yükleyici: `NetworkDataLoader.cs`

| Yer | Soru |
|---|---|
| [NetworkDataLoader.cs:14–27](../../src/Fraud.Collectors/Evaluation/NetworkDataLoader.cs) | Üç kural: yalnızca DoH, CDN/bulut listesi, herkese açık olmayan IP atılır. Ağa istek atılıyor mu? (Hayır. Yalnızca toplayıcıların yazdığı satırlar okunuyor.) |
| NetworkDataLoader.cs:42–45 | **Yalnızca DoH** (`s.Transport == DnsTransport.Doh`, :43). Neden? (Düz UDP/TCP cevabını servis sağlayıcı değiştirmiş olabilir. RIPEstat ve InternetDB'ye giden IP'ler de yalnızca DoH'tan alınıyor. Kural iki yerde aynı kalsın.) |
| NetworkDataLoader.cs:50–53 | Engel işaretli cevabın IP'si listeye girmiyor. Sonuç türü yine "engel işareti" sayılıyor. Neden? (Engel IP'si barındırma bilgisi değil. Engel sayfası IP'si bütün engelli siteleri tek "ağ"da toplardı.) |
| NetworkDataLoader.cs:54–58 | NS adı kayıtlı alan adına indirgeniyor. |
| NetworkDataLoader.cs:72–76 | **CDN işareti, iki kaynağın VEYA'sı** (:75). Kayıttaki `cdn_or_cloud` toplama günündeki listeyle yazılmıştı. Liste sonradan genişlerse eski satır güncellenmez. Bugünkü liste de okunuyor. Biri "CDN" diyorsa CDN. Bu neden tutucu taraf? (Yanlışlıkla "aynı ağ" bağı kurmaz. Hata yönü: bir bağ kaçırılabilir, ama sahte bağ kurulmaz.) Not: Kayıttaki alan bir metin (CDN adı), `null` değilse CDN demek. |
| NetworkDataLoader.cs:77–80 | InternetDB: Hata satırı atılıyor (`Outcome != Error`, :78). `Listed` yalnızca `Success` ise doğru. Neden hata "kayıt yok" sayılmamalı? |
| NetworkDataLoader.cs:82–87 | Ölçüm konumları ve kullanılmayan hata satırı sayıları raporda yazılıyor (NetworkCommands.cs:70–71). |
| NetworkDataLoader.cs:90–95 | Ad gözlemlerinden ad → birim kimliği eşlemesi. Ad bu eşlemede yoksa yüklenmiyor. |
| NetworkDataLoader.cs:97–100 | **`PublicIp`.** IP tek yazıma indiriliyor (`NetworkAddress.Canonical`), sonra izin denetiminden geçiyor. 127.0.0.1, 10.x gibi adresler atılıyor. Neden? (Park edilmiş pek çok ad aynı yerel adrese çözülür. Bunlar "aynı ağ" olarak bağlansaydı ilgisiz adlar tek kümeye düşerdi.) Neden önce tek yazım? (Aynı adresin garip yazımları süzgeçten kaçmasın.) |

### 2.9 Komutlar: `NetworkCommands.cs` ve `EvaluationCommands.cs`

| Yer | Soru |
|---|---|
| [NetworkCommands.cs:15–24](../../src/Fraud.Collectors/Evaluation/NetworkCommands.cs) | Yapılandırma neden `eval-run` ile aynı dosya? (Referans zamanı, bölme ve tohum aynı kuralla hesaplansın. Betimleme kendi "referansını" uydurmasın.) Kilit dosyasına dokunuluyor mu? |
| NetworkCommands.cs:51–62 | Aynı yükleyici, aynı kimlik anahtarı, aynı referans kuralı, ağ kayıtları, dizin. |
| NetworkCommands.cs:66–75 | Başlık satırları: "tespit sonucu değildir", görünüm kuralı, veri sınırı, kullanılmayan hata satırları, dışarıda kalanlar, payda, aralık. |
| NetworkCommands.cs:78–84 | Önce sinyal bölümü (`index.ProfileOf`), sonra pozitif kümeleri. |
| NetworkCommands.cs:87–89 | "Sonra" bölümü **en sonda**. Neden? (Okuyan bu sayıları tespit sonucu sanmasın.) |
| NetworkCommands.cs:97–98 | `AfterHeading` neden sabit bir metin? (Karar kuralı bu ifadeyi birebir istiyor. Test de onu arıyor.) |
| NetworkCommands.cs:100–126 | **`AfterSection`.** Pencere yoksa yalnızca "-" (:111–116). Pencere tarihleri ve kural yazılıyor (:118–121). Hesap `index.ProfileAfter(s, window)` ile ve `seedScope: "after|"` ile (:123). Sınır notu `DnsAfter` (:124). Penceresi olmayan birim neden "kayıt yok" sayılmıyor, tabana girmiyor? |
| [EvaluationCommands.cs:150–160](../../src/Fraud.Collectors/Evaluation/EvaluationCommands.cs) | `eval-run` ağ verisini duyarlılık satırı için okuyor. Aynı yükleyici, aynı `ProfileOf`: her pozitif yalnızca kararından önce sorgulanmış kaydı görüyor. CDN listesi ya da IP süzgeci verilmezse ne olur? (Ağ kenarı yok. Rapor bunu yazıyor: EvaluationRunner.cs:241–242.) |
| EvaluationCommands.cs:135–141 | Ablasyon yolu ağ verisi almıyor. Bu satırı etkiliyor mu? (Ablasyon tablosu duyarlılık satırını basmıyor. Bölüm 4.2, madde 5.) |
| [NetworkDescribeTests.cs:48, :142, :206](../../tests/Fraud.Integration.Tests/Evaluation/NetworkDescribeTests.cs) | Komut yalnızca toplu sayı basıyor, görünüm anına ve küçük hücreye uyuyor. "Sonra" bölümü ayrı, etiketli ve tek ortak pencere kullanıyor. Yapılandırma yoksa hiçbir şeye dokunulmuyor. |

### 2.10 Kontrol kurulumunda erken çakışma denetimi: `ControlCommands.cs`

| Yer | Soru |
|---|---|
| [ControlCommands.cs:535–564](../../src/Fraud.Collectors/Control/ControlCommands.cs) | **`RefuseIfBuiltAsync`.** İki denetim: (1) veritabanında bu grup ve hafta kurulmuş mu (:547–551), (2) dört dosyadan biri var mı (:553–563). Neden dosya denetimi de? (Veritabanında kayıt yokken dosya kalmış olabilir: yarıda kalmış eski bir deneme ya da başka makinede kurulan hafta.) |
| ControlCommands.cs:560–562 | Mesajda yalnızca taahhüt adı ve dosya türü. Alan adı yok. |
| ControlCommands.cs:566–577 | Taahhüt adı ve dört dosya: liste, taahhüt açıklaması, açık taahhüt, manifest. |
| ControlCommands.cs:113, :166, :316, :367; [G2Wikidata.cs:243, :345](../../src/Fraud.Collectors/Control/G2Wikidata.cs) | Her kurucu bunu **ilk** sorgudan önce çağırıyor. Önceden çakışma yaklaşık 600 sertifika kaynağı sorgusundan sonra görülüyordu. Bunun bedeli neydi? (Kaynağa gereksiz yük, Kural 2'deki "düşük hız" ilkesi.) |
| ControlCommands.cs:640–676 | **Liste silme.** Liste dosyası `CreateNew` ile yazılıyor (:649). Taahhüt adımı istisna fırlatırsa (:659–665) ya da sıfırdan farklı kod dönerse (:667–673) liste dosyası siliniyor. Neden? (Taahhütsüz bir liste sonradan "taahhüt edilmiş" sanılabilirdi ve aynı adla yeniden kurmayı engellerdi.) Silmek neden başka bir kurulumun dosyasına dokunmuyor (:669)? |
| [ControlBuildTests.cs:435–466, :467–495](../../tests/Fraud.Integration.Tests/Control/ControlBuildTests.cs) | Var olan her dosya türü için kurulum, hiçbir sertifika kaynağı sorgusu yapılmadan duruyor. Başarısız taahhüt arkasında liste dosyası bırakmıyor. |

### 2.11 G3a deneme kaydı: `ResponseRows`

| Yer | Soru |
|---|---|
| [G3aTrial.cs:28–44](../../src/Fraud.Collectors/Control/G3aTrial.cs) | `ResponseRows`: her denemede cevabın toplam sertifika satırı (ayrıştırılan + atlanan), aya bakmadan. Hata ya da bozuk cevapta `null`, 0 değil. Neden? (`MonthDomains = 0` iki farklı şey olabilir: kaynak boş cevap verdi ya da cevap doluydu ama hedef ayda sertifika yoktu. Biri kaynak, öteki ay seçimi sorunu.) |
| G3aTrial.cs:111–126 | Satır sayısı kayda yazılıyor. Başarı kuralı (:123–124) **değişmedi**: Satır sayısı sınıfı ve "geçti" kararını etkilemiyor. Neden bu önemli? (Deneme bir kez yapıldı. Kuralı sonradan değiştirmek, deneme sonucunu değiştirmek olurdu.) |
| G3aTrial.cs:131–133 | Ekranda hata için "bilinmiyor (hata)" yazıyor. |
| G3aTrial.cs:179–193 | `ResponseRowCount`: HTTP hatası ya da geçersiz JSON → `null`. |
| G3aTrial.cs:39–41 | Eski kayıtta bu alan yok (boş liste). Eski kayıt değiştirilmiyor, deneme yeniden yapılmıyor. |
| [ControlBuildTests.cs:415–422](../../tests/Fraud.Integration.Tests/Control/ControlBuildTests.cs) | Satır sayısı boş cevap ile hatayı nasıl ayırıyor? |

### 2.12 Durum betiği: `deploy/linux/status.sh`

| Yer | Soru |
|---|---|
| [status.sh:6–15](../../deploy/linux/status.sh) | Çıkış kodları: 0 temiz, 1 uyarı ya da beklenmeyen port, 2 uyarı hattı kör, 3 konteyner sorunu. Öncelik 2 > 3 > 1. Kontrol kurulumu çalışırken durmuş `network` servisi neden **beklenen** bir durum? (Sertifika kaynağı kilidi: İki süreç aynı kaynağa aynı anda gitmesin.) |
| status.sh:96–105 | **`tools_running`.** Proje adı bu projenin bir konteynerinin etiketinden okunuyor. Başka bir compose projesinin `tools` konteyneri neden sayılmamalı? Anlaşılamazsa "hayır" dönüyor. Bu neden güvenli taraf? (Eski davranış: durmuş network yine sorun sayılır.) |
| status.sh:142–156 | Yalnızca `network:exited` ve `network:created` affediliyor, o da yalnızca `tools` çalışırken. Sağlıksız ya da hiç olmayan `network` yine kod 3. |
| status.sh:158–163 | Özet "bilgi:" diye yazıyor, çıkış kodu değişmiyor. |
| [StatusCheckTests.cs:96–124](../../tests/Fraud.Integration.Tests/Monitoring/StatusCheckTests.cs) | Üç durum: tools çalışıyor ve network durmuş → temiz + bilgi. Tools çalışmıyor → konteyner sorunu. Network sağlıksız ya da başka bir servis durmuş → yine sorun. |

---

## 3. Elle hesaplama alıştırmaları

Cevaplar en altta.

**B1. DNS sonucu.** Bir birimin görünüm anından önceki son ölçüm gününde dört A/AAAA cevabı var: SERVFAIL, NOERROR boş (NoData), NXDOMAIN, zaman aşımı. Hangi `DnsState` seçilir? Aynı gün bir de başarılı A cevabı (IP 198.51.100.5) olsaydı? IP listesine hangi cevaplardan IP girer?

**B2. HHI.** Dört birim: birinci `[a]`, ikinci `[a]`, üçüncü `[a, b]`, dördüncü `[c]`. Ağırlıkları, payları, HHI'yi ve en büyük 3 ağın payını hesapla. Bu satır raporda yazılır mı? (İpucu: NetworkDescription.cs:285.)

**B3. Blok anahtarı.** `BlockOf` şu IP'ler için ne döner: (a) 203.0.113.5 (b) 203.0.113.200 (c) 203.0.114.5? Hangi ikisi aynı ağ anahtarını paylaşır? İkisinin de RIPEstat kaydı yoksa bağ kurulur mu?

**B4. Ortak pencere.** Verideki DoH ölçümleri 2026-11-13 ile 2026-11-28 (UTC) arasında her gün var. Değerlendirme anı 2026-11-29 10:00 UTC. (a) Pencere hangi günler? (b) Pozitif P'nin karar günü 2026-11-25 (TR). `AfterFrom` hangi an? Pencerede P için hangi günler kullanılabilir, hangisi seçilir? (c) Pozitif Q'nun karar günü 2026-11-28. Q için "sonra" profili var mı?

**B5. Duyarlılık satırı.** Test pozitifi 80, recall 40/80. Ayardaki bir pozitifle aynı kümede 12 test pozitifi var, bunların 9'u alarm vermiş. (a) İkinci satır ne olur? (b) Yazılır mı? (c) 12'nin 8'i alarm verseydi? (d) 12'nin 12'si alarm verseydi?

**B6. Zincir.** Pozitifler ve karar günleri: A (ayar, Ocak), T (test, Mart), L (dışarıda, Eylül). Bilinen anahtarlar (her biri sahibinin kendi karar gününden önce bilinen): A: {X}, T: {Y}, L: {X, Y}. Kenarları ve kümeleri yaz. T, `SameClusterAsTuning` kümesinde mi? L'nin X'i yalnızca Ekim'de (kendi kararından sonra) bilinseydi?

**B7. Küme raporu.** 60 pozitif. Çok üyeli küme boyutları: 2, 2, 3. Raporda (a) "çok üyeli kümedeki pozitif", (b) toplam küme sayısı, (c) çok üyeli küme sayısı nasıl yazılır?

---

## 4. Bilinen sınırlar ve açık noktalar

### 4.1 Bilinen sınırlar (kodda ve kararlarda yazılı)

- **Karardan önce neredeyse hiç ağ verisi yok.** DNS ölçümü 2026-11-13'te başladı. Pozitiflerde ağ satırları ve ağ kenarları büyük olasılıkla boş ya da küçük hücre. Kümeler bugün pratikte sertifika ve ad gövdesine dayanıyor.
- **Tek ölçüm konumu, yalnızca DoH.** Başka bir yerden ölçülseydi cevap farklı olabilirdi. Engel DNS cevabını değiştirebilir. DoH bunu azaltır ama kanıtlamaz.
- **CDN listesi sınırlı.** Listede olmayan büyük barındırıcılar "CDN dışı" sayılıyor ([NetworkDescription.cs:311](../../src/Fraud.Evaluation/Network/NetworkDescription.cs)). Böyle bir barındırıcının /24'ü ilgisiz siteleri "aynı ağ" diye bağlayabilir.
- **"Sonra" bölümünde ASN ve port pencereyle sınırlı değil** ([NetworkProfile.cs:145–146](../../src/Fraud.Evaluation/Network/NetworkProfile.cs)). DNS bütün gruplar için aynı haftada ölçülüyor, ama bir IP'nin InternetDB kaydı karardan sonraki herhangi bir haftadan gelebilir. "Aynı ölçüm dönemi" kuralı tam olarak yalnızca DNS için geçerli.
- **Ad gövdesi kaba bir kural.** Birebir eşitlik ama genel bir kelime (ör. yalnızca bir finans terimi ve rakam) ilgisiz iki operatörü bağlayabilir. Duyarlılık satırı için bu tutucu yöndedir (daha çok çıkarılır). `MovedIfUsedInSplit` ise bu yüzden abartılı çıkabilir.

### 4.2 Kodda ya da kararda açık noktalar (kod tarafına iletilecek)

1. **"Fark büyük" için sınır yazılmadı.** Rapor "Fark büyükse bu grup sızıntısıdır" diyor ama "büyük" tanımlı değil ([EvaluationRunner.cs:230, :250–251](../../src/Fraud.Evaluation/Running/EvaluationRunner.cs)). Karar kaydı bu sınırı **kilitli testten önce Kadircan'ın** belirlemesini istiyor (DECISIONS 2026-11-29 madde 2). Sınır sonuçtan sonra seçilirse yorum sonuca göre esner. Bu bir kod hatası değil, açık bir karar.
2. **Paylaşılan sertifika CDN kuralından muaf.** Ağ kenarında CDN IP'si hiç bağ kurmuyor. Ama sertifika kenarında böyle bir koruma yok ([PositiveClusters.cs:85–88](../../src/Fraud.Evaluation/Clustering/PositiveClusters.cs)). Bazı barındırma ve CDN hizmetleri, ilgisiz birçok müşterinin adını tek bir çok adlı (SAN) sertifikada toplar. İki pozitif böyle bir sertifikayı paylaşıyorsa "aynı operatör" sayılır. Duyarlılık satırında bu tutucu yöndedir, ama küme sayıları ve `MovedIfUsedInSplit` şişebilir. Öneri: Sertifikadaki ad sayısını ya da yayıncının CDN olup olmadığını kayda geçirip çok adlı sertifikaları ayrı saymak. Sonuç görülmeden karar verilmeli.
3. **`tools_running` her `tools` konteynerini kontrol kurulumu sayıyor.** [status.sh:98–105](../../deploy/linux/status.sh) yalnızca "bu projenin çalışan bir `tools` konteyneri var mı" diye bakıyor. `tools` servisiyle çalıştırılan başka bir komut da (ör. bir ölçüm ya da betimleme komutu) aynı konteyner etiketini taşırsa, o sırada gerçekten çöken bir `network` servisi "beklenen" sayılır ve uyarı yerine "bilgi:" yazılır. Bu bir doğrulama değil, kodu okurken çıkan bir çıkarım. Öneri: Kurulum komutlarının ayrı bir etiket ya da kilit dosyası bırakması ve betiğin ona bakması.
4. **"Sonra" bölümünde ASN ve port farklı haftalardan.** Madde 4.1'deki sınır, karar kaydındaki "kontrol grupları için aynı ölçüm dönemi" cümlesiyle tam örtüşmüyor. Kodda bilinçli yazılmış (InternetDB haftalık, pencereye düşmeyebilir). Ama port satırlarının yanındaki sınır notu ([NetworkDescription.cs:313](../../src/Fraud.Evaluation/Network/NetworkDescription.cs)) "sonra" bölümünde bunu ayrıca söylemiyor. Öneri: "Sonra" bölümü için port sınır notuna "ASN ve port penceredeki haftadan olmayabilir" eklemek.
5. **Ablasyon satırları duyarlılığı ağsız hesaplıyor.** `Ablation.Run`, `EvaluationRunner.Run`'u ağ profili vermeden çağırıyor ([EvaluationCommands.cs:135–141](../../src/Fraud.Collectors/Evaluation/EvaluationCommands.cs)). Her satır için duyarlılık yine hesaplanıyor ama hiçbir yerde basılmıyor. Ölçüm hatası değil, boşa iş. Biri ileride ablasyon tablosuna duyarlılığı eklerse, ana rapordan farklı (ağ kenarsız) bir küme kuralıyla basılmış olur. Öneri: Ya basılmadığını bir testle sabitlemek ya da ablasyonda hiç hesaplamamak.

---

## 5. Kendini sına

Cevapları görmeden, sesli ya da yazılı cevapla.

- **S1.** `net-describe` çıktısında neden eşik, alarm ve yanlış alarm oranı yok? Bir grubun %30'u NXDOMAIN ise bu bir sinyal mi?
- **S2.** Ağ görünüm anı nasıl hesaplanıyor? Neden sinyallerin kuralından alınıyor, ayrı yazılmıyor?
- **S3.** Aynı gün bir çözücü NXDOMAIN, öteki geçerli bir IP döndürürse sonuç ne? Neden hata hiçbir zaman "kayıt yok" sayılmıyor?
- **S4.** Görünüm anından önceki son ölçüm gününde IP yok, daha eski bir günde IP var. O eski IP neden kullanılmıyor?
- **S5.** Bir IP'nin RIPEstat kaydı karardan sonra sorgulanmışsa ne olur? Bu IP bir küme kenarı üretir mi?
- **S6.** Karardan sonraki bölüm neden birim başına "karardan sonraki ilk ölçüm" yerine ortak bir 7 günlük pencere kullanıyor? Karar günü neden iki bölüme de girmiyor?
- **S7.** "Tek taban" kuralı nedir? İç içe paydalar hangi gizliliği bozardı? Port satırları neden istisna?
- **S8.** HHI nedir? Çok ASN'li bir birim neden ağırlığını ağlarına bölüyor? Yoğunlaşma satırı hangi dört kapıdan geçmeden yazılmıyor?
- **S9.** `seedScope` ne işe yarıyor? Sinyal bölümünde neden boş?
- **S10.** Hangi üç kenar türü var? CDN IP'si ve ASN'i bilinmeyen IP neden hiç bağ kurmuyor? `|cdn` eki neden var?
- **S11.** Ad gövdesi nasıl çıkarılıyor? Neden benzerlik değil birebir eşitlik? Neden en az 5 karakter?
- **S12.** (Zincir kenarı.) Bir test pozitifi, ayardaki bir pozitife yalnızca test pozitifinden **sonra** karar verilen bir pozitif üzerinden bağlanıyor. Bu bir gelecek sızıntısı mı? Neden?
- **S13.** Kümeler neden bölmeye verilmedi? Bunun yerine ne yapılıyor? `MovedIfUsedInSplit` neyi ölçüyor?
- **S14.** Duyarlılık satırında ikinci recall ne zaman gizleniyor? Çıkarılanların isabet hücresi neden hiç basılmadığı halde denetleniyor?
- **S15.** `Union` neden kök olarak sıralamada küçük olanı seçiyor? Yol sıkıştırma sonucu değiştirir mi?
- **S16.** Yükleyici neden yalnızca DoH okuyor? Engel işaretli cevabın IP'si neden listeye girmiyor? Herkese açık olmayan IP'ler neden atılıyor?
- **S17.** CDN işareti neden kayıttaki işaret ile bugünkü listenin VEYA'sı? Bu hangi yöndeki hatayı önlüyor, hangisine izin veriyor?
- **S18.** Kontrol kurulumu çakışmayı neden ilk sorgudan önce arıyor? Taahhüt başarısız olunca liste dosyası neden siliniyor?
- **S19.** G3a kaydındaki `ResponseRows` hatada neden 0 değil `null`? Başarı kuralı neden değişmedi?
- **S20.** `status.sh --check` kontrol kurulumu sırasında durmuş `network` servisini neden sorun saymıyor? Bu kuralın zayıf yanı ne?

---

## Cevaplar

### Alıştırmalar

**B1.** Sıra: NxDomain (3) < NoData (4) < ServerFailure (5) < OtherError (6). En küçük sayı NxDomain, sonuç `NxDomain`. Başarılı bir A cevabı da olsaydı `Resolves` (1) kazanırdı. IP listesine yalnızca `StateOf == Resolves` olan cevapların IP'leri girer (NetworkProfile.cs:177–179). Yani yalnızca 198.51.100.5.

**B2.** Ağırlıklar: a = 1 + 1 + 0,5 = 2,5. b = 0,5. c = 1. n = 4. Paylar: 0,625, 0,125, 0,25. HHI = 0,390625 + 0,015625 + 0,0625 = **0,46875**. En büyük 3 ağ = hepsi, pay = 4 / 4 = 1,0. Raporda yazılmaz: n = 4 < 10 ve farklı ağ = 3 < 5. Yalnızca "farklı ağ=<5 (az birim ya da az ağ: pay ve HHI yazılmaz)" yazar.

**B3.** (a) `v4:cb0071` (203 = cb, 0 = 00, 113 = 71). (b) `v4:cb0071`. (c) `v4:cb0072`. (a) ile (b) aynı /24'te. İkisinin de RIPEstat kaydı yoksa `CdnOrCloud == null` olur ve hiç anahtar üretilmez (PositiveClusters.cs:96). Bağ kurulmaz.

**B4.** (a) Son ölçüm günü 2026-11-28. Pencere 2026-11-22 – 2026-11-28 (7 gün, iki uç dahil). (b) `AfterFrom` = 2026-11-26 00:00 TR (= 2026-11-25 21:00 UTC). Kullanılabilir günler: sorgu anı bu andan sonra ve UTC günü pencerede olanlar. Pratikte 2026-11-26'dan 2026-11-28'e kadar (2026-11-25 UTC günündeki 21:00 sonrası bir ölçüm de girer). Seçilen gün en sonuncusu: 2026-11-28. (c) `AfterFrom` = 2026-11-29 00:00 TR (= 2026-11-28 21:00 UTC). Pencerenin son günü 2026-11-28 UTC. O gün 21:00 UTC'den sonra bir ölçüm yoksa Q'nun "sonra" profili yok. Q tabana girmez, "kayıt yok" sayılmaz.

**B5.** (a) Kalan 80 − 12 = 68 pozitif, isabet 40 − 9 = 31. İkinci satır 31/68. (b) Çıkarılan 12 ≥ 5, kalan 68 ≥ 5, çıkarılanların hücresi 9/12: isabet 9 ≥ 5 ama tümleyen 3 < 5, küçük hücre. İkinci satır **yazılmaz**. Yazılsaydı iki satırın farkından "12 kişiden 9'u alarm verdi, 3'ü vermedi" bulunurdu. "Çıkarılan test pozitifi: 12" yazılır, çünkü kalan küçük değil. (c) 8/12: tümleyen 4 < 5, yine gizli. (d) 12/12: tümleyen 0, gizli. Çıkarılanların isabeti 5 ile 7 arasında olmalı (5/12, 6/12, 7/12), ancak o zaman yazılır.

**B6.** Anahtar X: A ve L → kenar A–L. Anahtar Y: T ve L → kenar L–T. Birleşim-bul: {A, L, T} tek küme. Kök sıralamada en küçük kimlik. T, `SameClusterAsTuning` kümesinde ve duyarlılık satırında çıkarılır. L, X'i yalnızca kendi kararından sonra bilseydi, L'nin X anahtarı hiç üretilmezdi (görünüm L'nin karar gününden önceki son an). Kenar A–L olmaz. A tek, {L, T} ayrı bir küme olur. T çıkarılmaz.

**B7.** Çok üyeli kümedeki pozitif: 2 + 2 + 3 = 7. "7/60" ama tümleyen 53, isabet 7 ≥ 5. Küçük hücre değil, yazılır: "7/60 = 11.67%". Toplam küme sayısı: çok üyeli küme sayısı 3 < 5 olduğu için "-". Yazılsaydı 3 + 53 = 56'dan çok üyeli küme sayısı çıkarılırdı. Çok üyeli küme: `Cell(3)` = "<5". Boyut dağılımı: ("2", 2), ("3-4", 1), ("5-9", 0), ("10+", 0). Hepsi 5'ten küçük: "2=<5, 3-4=<5, 5-9=<5, 10+=<5". Birden çok bültene yayılan küme: "- (çok üyeli küme küçük hücre)".

### Sınama soruları

**S1.** Çünkü bu bir betimleme, tespit değil. Hiçbir eşik seçilmiyor, hiçbir birime alarm verilmiyor. %30 NXDOMAIN yalnızca "o gün çözücünün cevabı"dır. Bir sinyal olarak kullanılacaksa önce kural olarak yazılmalı, ayar verisinde eşiği seçilmeli ve kilitli testte ölçülmeli. Ayrıca karardan önce DNS verisi olan pozitif çok az, yani bu oran şu an çok küçük bir alt kümeden geliyor.

**S2.** `AsOfView.Create(birim, referans − 1 tik)`'in `AsOf` değeri: referans gününden önceki son TR gününün son anı. Ayrı yazılsaydı iki kural zamanla ayrışabilirdi. Örneğin biri günün sonunu TR yerine UTC alırdı ve ağ bölümü karar gününün ilk saatlerini görürdü. Tek yerden alınca sinyal ile ağ bölümü aynı anı görür.

**S3.** `Resolves`. Sıra önceliktir, en küçük sayı kazanır. Gerçek bir cevap varsa ad çalışıyordur, öteki çözücünün hatası bunu değiştirmez. Hata "kayıt yok" sayılmaz, çünkü hata bir ölçüm başarısızlığıdır, sitenin bir özelliği değil. Zaman aşımını "ad yok" diye yazmak, ağ sorunlarını sitelere yapıştırmak olurdu.

**S4.** Çünkü artık geçerli olmayabilir. Eski günlerin IP'lerini eklemek, bugün o IP'de olmayan bir siteyi o ağda gösterirdi. Yalnızca görünüm anından önceki son ölçüm günü kullanılıyor.

**S5.** `ViewOf` yalnızca üst sınırdan (görünüm anından) önceki kayıtları okur. Karardan sonraki RIPEstat kaydı görünmez. IP'nin `CdnOrCloud`'u `null` kalır, yani ASN bilinmiyor. Bu IP hiçbir küme kenarı üretmez ve ASN satırlarına girmez.

**S6.** Birim başına ilk ölçüm seçilseydi, Ocak'ta karar verilen pozitif ile dün karar verilen pozitif farklı haftalarda ölçülürdü. Kontroller de başka günlerde ölçülürdü. Gruplar arasındaki fark siteden değil takvimden gelebilirdi. Ortak pencerede herkes aynı haftada ölçülür. Karar günü dışarıda, çünkü bülten gün içinde yayımlanır. O günkü ölçüm engelden önce de sonra da olabilir. Sinyal bölümü de o günü görmez.

**S7.** Her oranın paydası aynı: DNS kaydı bilinen birimler. İç içe paydalar (ör. "ASN'si bilinenler içinde CDN payı") her alt satırda üst satırın sayısını açık ederdi. Üst satırın tümleyeni küçükse (41 bankanın 40'ı çözülüyorsa) küçük hücre kuralı bütün alt satırları gizlemek zorunda kalırdı. Port satırları doğası gereği iç içe (CDN dışı → InternetDB cevabı → kaydı var). Orada üst satır küçük hücreyse alt satır yazılmıyor.

**S8.** Herfindahl-Hirschman endeksi: payların karelerinin toplamı. 1 = hepsi tek ağda, 0'a yakın = çok dağınık. Çok IP'li bir site tek başına bir ağı büyük göstermesin diye her birim toplam 1 ağırlık taşıyor. Dört kapı: payda satırı küçük hücre değil, veri var, en az 10 birim ve en az 5 farklı ağ, en büyük k ağın birim karşılığı ve tümleyeni en az 5.

**S9.** Bootstrap tohumuna eklenen bölüm adı. "Sonra" bölümünde `"after|"`, böylece iki bölüm aynı rastgele diziyi paylaşmaz ve aralıkları birbirine bağlı olmaz. Sinyal bölümünde boş, çünkü eski tohumlar aynen kalsın. Bu bölüm eklenmeden önceki çıktılar bayt bayt aynı kalır.

**S10.** Ortak sertifika (veriliş kimliği), ad gövdesi, ortak ağ (aynı IP ya da aynı /24, /48). CDN IP'si binlerce ilgisiz siteyi paylaşır. Bağ kursaydı her şey tek kümeye düşerdi. ASN'i bilinmeyen IP'nin CDN olup olmadığını bilmiyoruz, bu yüzden bağ kurmuyoruz. `|cdn` eki anahtarı ayırır: İki taraf aynı IP'yi farklı günlerin RIPEstat kaydıyla biri CDN, biri CDN dışı görürse bağ kurulmaz.

**S11.** Soldaki etiket, `Fold` ile katlanır (punycode, Türkçe harf, küçük harf), rakamlar ve uçtaki tireler atılır. Birebir eşitlik, çünkü benzerlik puanı yeni bir eşik ister. O eşik de sonuca bakılarak ayarlanmaya açıktır. En az 5 karakter, çünkü kısa gövdeler ilgisiz pek çok adı bağlardı. Rakamdan ibaret adlar boş gövde verir ve hiçbir şeyi bağlamaz. Sayı marka listesindeki sınırla aynı.

**S12.** Hayır. (1) Her anahtar, sahibinin kendi karar gününden önce bilinen kayıtla üretildi. Hiçbir pozitif kendi kararından sonraki bir bilgiyi kullanmadı. (2) Küme bir tahmin girdisi değil. Sinyal, eşik ve tahminler onu hiç görmüyor. Yalnızca "bu test pozitifi ayardaki bir pozitifle aynı operatöre mi ait" sorusunu cevaplıyor ve duyarlılık satırında hangi test pozitifinin çıkarılacağını seçiyor. (3) Yön tutucu: Daha çok bağ daha çok çıkarma demek, yani sızıntı abartılır, gizlenmez. Köprü pozitif ayarda ya da testte olmak zorunda değil. Bu yüzden bütün pozitifler kümeleniyor.

**S13.** Zamana göre bölme önceden kayıtlı ve onaylı. Kümeleri bölmeye vermek, bölme kuralını sonuçlar yaklaşırken değiştirmek olurdu (DECISIONS 2026-11-25 madde 2). Bunun yerine duyarlılık satırı: aynı eşik ve tahminlerle iki recall. `MovedIfUsedInSplit`, kümeler bölmeye verilseydi bölmesi değişecek pozitif sayısını veriyor. Bölmenin kendisi değişmiyor. Bu sayı yalnızca Kadircan'ın karar vermesi için var.

**S14.** Çıkarılan sayı 5'ten küçükse, kalan 5'ten küçükse ya da çıkarılanların isabet hücresi (isabet ya da tümleyeni) 5'ten küçükse. Çıkarılanların hücresi basılmıyor, ama iki satır yan yana olduğu için okuyan onu çıkarma yaparak bulabilirdi: birim farkı ve isabet farkı. Bu yüzden denetleniyor.

**S15.** Sonuç ekleme sırasından bağımsız olsun. Aynı veri her makinede ve her çalıştırmada aynı küme kimliklerini versin. Küme kimliği böylece "kümedeki en küçük birim kimliği" olur. Yol sıkıştırma yalnızca hız içindir. Kökü değiştirmez, yalnızca köke giden yolu kısaltır.

**S16.** Düz UDP/TCP cevabını servis sağlayıcı değiştirmiş olabilir. IP kaynaklarına da yalnızca DoH IP'leri gidiyor, kural aynı kalsın. Engel IP'si barındırma bilgisi değil, bütün engelli siteleri tek "ağ"da toplardı. Herkese açık olmayan adresler (127.0.0.1, 10.x) park edilmiş pek çok ilgisiz adda ortaktır. Bağlasalardı ilgisiz adlar tek kümeye düşerdi.

**S17.** Kayıttaki işaret toplama günündeki listeyle yazıldı. Liste sonradan genişlerse eski satır güncellenmez. İkisinden biri "CDN" diyorsa CDN sayılıyor. Önlenen hata: CDN IP'si üzerinden sahte "aynı ağ" bağı. İzin verilen hata: Gerçek bir bağ kaçabilir. Ölçüm dürüstlüğü için sahte bağ daha kötü, çünkü sızıntıyı ve küme boyutunu şişirir.

**S18.** Önceden çakışma yaklaşık 600 sertifika kaynağı sorgusundan sonra görülüyordu. Kaynağa gereksiz yük ve boşa zaman. Şimdi veritabanı ve dört dosya ilk sorgudan önce denetleniyor. Taahhüt başarısız olursa liste siliniyor, çünkü taahhütsüz bir liste sonradan "taahhüt edilmiş" sanılabilirdi ve aynı adla yeniden kurmayı engellerdi. Dosyayı az önce `CreateNew` ile bu süreç yazdığı için silmek başka bir kurulumun dosyasına dokunmaz.

**S19.** Hatada kaç satır olduğu bilinmiyor. 0 yazmak hatayı "boş cevap" gibi gösterirdi. Başarı kuralı değişmedi, çünkü deneme bir kez yapıldı. Kuralı sonradan değiştirmek sonucu değiştirmek olurdu. Satır sayısı yalnızca ileride "boş cevap" ile "hedef ayda sertifika yok" ayrımı için kayda geçiyor.

**S20.** Kurulum sırasında `network` servisi bilerek durduruluyor (sertifika kaynağı kilidi: aynı kaynağa iki süreç aynı anda gitmesin). Yalnızca durmuş hâli ve yalnızca `tools` çalışırken affediliyor. Sağlıksız ya da hiç olmayan `network` yine sorun. Zayıf yanı: Betik "kurulum mu çalışıyor" diye değil, "bu projenin bir `tools` konteyneri çalışıyor mu" diye bakıyor. Başka bir `tools` işi sırasında gerçekten çöken bir `network` uyarı vermeyebilir (Bölüm 4.2, madde 3).
