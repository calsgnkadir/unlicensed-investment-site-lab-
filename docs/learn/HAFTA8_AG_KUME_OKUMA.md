# Ağ betimlemesi ve pozitif kümeleri okuma rehberi (Hafta 8)

Hafta 7'de sinyalleri ölçtük. Hafta 8'de iki yeni soru var: (1) SPK pozitifleri belirli ağlarda toplanıyor mu, kontrol gruplarından farklı mı? (2) Pozitifler arasında "aynı operatör" bağları var mı ve bu bağlar ayar ile test arasında bir sızıntı yaratıyor mu? Kadircan, bu rehberin amacı bu kodun her satırını mülakatta anlatabilmen.

Nasıl çalışacaksın:

1. Bölüm 1'i oku. "Betimleme tespit değildir" ve "aynı ağ, aynı sahip değildir" fikirleri oturmadan koda geçme.
2. Bölüm 2'deki tabloları sırayla izle. Dosyayı aç, satırı oku, soruyu **koda bakmadan** cevapla.
3. Bölüm 3'teki elle hesaplama alıştırmalarını kâğıtta çöz.
4. Bölüm 4'te bilinen sınırları ve kodda açık noktaları oku.
5. Bölüm 5'teki sınama sorularını cevaplara bakmadan cevapla. Cevaplar en altta.

Satır numaraları 2026-12-26 tarihli main koduna göre (478ba51). 2026-12-25 ve 26'da değişen kuralların kısa okuması Bölüm 2.13'te. Sertifika sayısı kuralı bu commit'ten sonra değişti, 2.13 A ve E güncel hâlini fonksiyon adlarıyla anlatıyor. Kod değişirse fonksiyon adıyla ara. Önce [HAFTA7_SINYAL_OKUMA.md](HAFTA7_SINYAL_OKUMA.md) bitmiş olmalı: `AsOfView`, `DayGrid`, küçük hücre kuralı, tümleyen kuralı ve `Splitter` burada bilindiği varsayılıyor.

Ön okuma: [DECISIONS.md](../DECISIONS.md) içindeki şu kayıtlar: Hafta 8 ağ betimlemesi tablosu, "2026-11-24: Karardan sonraki ağ durumu ayrı bölümde", "2026-11-25: Küme kararları", "2026-11-29: Karardan sonraki ağ bölümü, duyarlılık satırı ve dört küçük düzeltme", 2026-12-25 kayıtları (kontrol kurulumu ve "Kilitli test öncesi dört karar") ile 2026-12-26 kayıtları. [KONTROL_GRUBU_YONTEMI.md](../research/KONTROL_GRUBU_YONTEMI.md) 7.5 (küme kenarları).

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
| NetworkProfile.cs:217–223 | **`ViewOf`.** Aynı IP için aralıktaki **en son** RIPEstat ve InternetDB kaydı. Üst sınırdan sonraki kayıt hiç okunmuyor. Karardan sonra sorgulanmış bir RIPEstat kaydı varsa IP ne olur? ([NetworkAnalysisTests.cs:192](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs): ASN bilinmiyor sayılır.) |
| [NetworkAnalysisTests.cs:224](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs) | Eski günde bir IP, son günde NXDOMAIN ve SERVFAIL var. Sonuç neden NXDOMAIN ve IP listesi neden boş? |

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
| [NetworkDescription.cs:45–61](../../src/Fraud.Evaluation/Network/NetworkDescription.cs) | Sınıf yorumundaki altı başlık: tespit değil, taban, küçük hücre, çıkarma, aralık, ASN. Her birini tek cümleyle söyle. |
| NetworkDescription.cs:47–49 | **Tek taban kuralı.** Her oranın paydası aynı: görünüm anında DNS kaydı bilinen birimler (adres dönmeyenler dahil). İç içe paydalar neden tehlikeli? "41 bankanın 40'ı çözülüyor" örneğinde ne olurdu? |
| NetworkDescription.cs:50–56 | Yazılmayan bir "diğer" hücresinin olması çıkarmayı neden tek başına önlemiyor? (Kalan küçükse o da bir küçük hücredir. Bölüm 2.13 D.) Neden yalnızca port satırları iç içe? |
| NetworkDescription.cs:59–60 | ASN numarası ne zaman yazılıyor? Kontrol grubunda neden hiç yazılmıyor (Kural 4)? |
| NetworkDescription.cs:64–68 | `TopK = 3` ve web portları (80, 443). Neden önceden yazıldı? |
| NetworkDescription.cs:70–92 | **`Compute` ve `seedScope`.** Referansı olmayan ve pozitife bağlı (E05) birimler neden ana satırlara girmiyor (:79–81)? `seedScope` sinyal bölümünde neden boş, "sonra" bölümünde neden `"after|"`? |
| NetworkDescription.cs:94–99 | `Label`: Pozitiflerde alt grup ayrılmıyor. Kontrolde "grup / alt grup". |
| NetworkDescription.cs:101–135 | **`Concentrate` ve HHI.** Her birim toplam 1 ağırlık taşıyor. Birden çok ağı varsa ağırlığı eşit bölünüyor. Pay = ağırlık / n, HHI = Σ pay². Neden çok IP'li bir site tek başına bir ağı "büyük" gösteremiyor? Elle örnek Bölüm 3, B2. |
| NetworkDescription.cs:137–153 | `Row`: tohum anahtarı (:141), taban (:148–150), "yeterli örnek yok" (:152–153). G2 kuralı burada da neden uygulanıyor? |
| NetworkDescription.cs:155–157 | İç içe port zinciri: CDN dışı IP'si olan → InternetDB cevabı bilinen → InternetDB'de kaydı olan. Neden yalnızca CDN dışı IP'ler? (CDN IP'sindeki portlar sitenin değil CDN'indir.) |
| NetworkDescription.cs:159–169 | Ortak ASN listesi: yalnızca pozitiflerde ve "yeterli örnek yok" değilse. Hangi ASN'in yazılacağına `ListableAsns` (:190–222) karar veriyor (Bölüm 2.13 D). |
| NetworkDescription.cs:171–185 | Satırlar: NXDOMAIN, SERVFAIL, NS bilinen, NS yoğunlaşması, yalnız CDN, CDN dışı, iki ASN yoğunlaşması, ortak ASN, port satırları. "Yalnız CDN" tanımı (:178) neden "ASN'si bilinen en az bir IP var ve hiçbiri CDN dışı değil"? |
| NetworkDescription.cs:266–284 | `RateOf`: 10'dan az birimde oran yok. Aralık küme düzeyinde, pozitifte ayrıca bülten düzeyinde. Tohum `config.Seed + "|network|" + key` (:278). Aynı veri neden her zaman aynı aralığı verir? |
| NetworkDescription.cs:286–343 | **`ToText`.** Birim ve taban kapsama sayıları, yalnızca 5'ten küçükse gizleniyor (:302–305). "Yeterli örnek yok" grupta ağ oranı yok (:306–310). |
| NetworkDescription.cs:316–324 | **Çıkarım kapıları (1): pay satırı.** NS yoğunlaşması yalnızca "NS bilinen" satırı küçük hücre değilse. ASN yoğunlaşması (bütün IP'ler) yalnızca "yalnız CDN" **ve** "CDN dışında" ikisi de küçük hücre değilse ve ikisi de çıkarma yüzünden gizlenmediyse (:320–322). Neden ikisi birden? (ASN'si bilinen birim = ikisinin toplamı. Biri gizliyken bu payda öbürünü geri verirdi.) |
| NetworkDescription.cs:334–339 | **Çıkarım kapıları (2): port zinciri.** Üst satır küçük hücreyse ya da gizlendiyse alt satır "-" yazılıyor. |
| NetworkDescription.cs:354–386 | **Çıkarım kapıları (3): yoğunlaşma satırı.** Dört kapı: payda satırı yazılabiliyor (:364), veri var (:368), en az `minCount` birim **ve** en az 5 farklı ağ (:372), en büyük k ağın birim karşılığı ve tümleyeni en az 5 (:378). Son kapı kapalıysa pay da HHI da "-". Neden 2–4 ağda HHI yazılmıyor? (Ağ başına sayıyı geri hesaplatabilirdi.) |
| NetworkDescription.cs:390–408 | `Limits`: Her satırın yanına yazılan veri sınırı. `Dns` ile `DnsAfter` farkı ne? `IpAfter` (:402–407) neden yalnızca "sonra" bölümünde ekleniyor? |
| [NetworkAnalysisTests.cs:246](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs) | HHI elle örneği: 0,46875. |
| NetworkAnalysisTests.cs:259, :276, :301, :316, :335, :353 | Küçük hücre testleri: küçük gruplarda kesin sayı ve ASN yok; ASN yalnızca pozitiflerde ve sayı ile tümleyen en az 5 iken; port satırları üst satır küçükken gizli; yoğunlaşma, paydası küçükken yazılmıyor; çok üyeli küme azken toplam küme sayısı gizli. |

### 2.5 Pozitif kümeleri: `PositiveClusters.cs`

| Yer | Soru |
|---|---|
| [PositiveClusters.cs:41–58](../../src/Fraud.Evaluation/Clustering/PositiveClusters.cs) | Üç kenar kuralını söyle. Görünüm kuralı ne? Belirlenimcilik nasıl sağlanıyor? |
| PositiveClusters.cs:61–65 | `MinStemLength = 5`. Neden marka listesindeki sınırla aynı sayı? |
| PositiveClusters.cs:81–94 | **`NameStem`.** Soldaki etiket → `Fold` (punycode, Türkçe harf, küçük harf) → rakamlar atılır → uçtaki tireler atılır → en az 5 karakter. Benzerlik değil, **birebir eşitlik**. `borsa-24` → `borsa`, `1234` → `null`. Neden rakamdan ibaret bir ad boş gövde verip hiçbir şeyi bağlamamalı? |
| PositiveClusters.cs:96–172 | **`Edges`.** Her pozitif için anahtarlar üretiliyor, aynı anahtarı paylaşanlar bağlanıyor. Çok siteli ya da site sayısı bilinmeyen sertifika bağlamıyor (:148–162, Bölüm 2.13 A). |
| PositiveClusters.cs:114–115 | Her pozitif **kendi** karar gününden önceki görünümle (`AsOfView.Create(s, referans − 1 tik, ...)`). Sinyallerle aynı kural. |
| PositiveClusters.cs:116–123 | Sertifika anahtarı: veriliş kimliği (`c-…`). Ön sertifika ile son hal aynı kimliği taşır (Hafta 7). |
| PositiveClusters.cs:125–128 | Ad gövdesi anahtarı. Ad zaman taşımaz. |
| PositiveClusters.cs:130–138 | **Ağ anahtarı.** ASN'i bilinmeyen IP (`CdnOrCloud == null`) hiç anahtar üretmiyor (:131). CDN IP'si anahtarı `|cdn` ekiyle üretiliyor (:134–137). Neden ek? (Bir taraf aynı IP'yi CDN, öteki CDN dışı görürse bağ kurulmasın.) Her IP için iki anahtar: IP'nin kendisi ve bloğu. |
| PositiveClusters.cs:144–169 | **Zincir kenarları.** Aynı anahtarı paylaşan üyeler kimliğe göre sıralanıp a–b, b–c, ... diye bağlanıyor. Bütün çiftler neden yazılmıyor? Bağlantılı bileşen için zincir neden yeterli? Not: Bu "zincir", Bölüm 2.7'deki "zincirle bağlanma" ile aynı şey değil. Burası tek bir anahtar içindeki düzen. Orada farklı anahtarlar üzerinden geçiş var. |
| PositiveClusters.cs:174–202 | **`Analyze`.** Kümeler, boyutlar, birden çok bültene yayılan kümeler, kenar türüne göre bağlanan pozitifler, CDN yüzünden bağlanmayanlar. `HeldBackByCdn` (:196–198) neden "başka hiçbir ağ kenarı olmayan" pozitifleri sayıyor? |
| PositiveClusters.cs:204–221 | **`MovedIfUsedInSplit`.** Bölme iki kez hesaplanıyor: bugünkü küme kimlikleriyle ve yeni kümelerle. Bölmesi değişen pozitif sayılıyor. Bölmenin kendisi **değiştirilmiyor**. Neden yalnızca pozitifler? (:209–210.) |
| PositiveClusters.cs:223–252 | **`SameClusterAsTuning`.** Bütün pozitifler kümeleniyor (ayar, test ve dışarıda kalanlar). Ayardaki en az bir pozitifle aynı kümeye düşen pozitiflerin kümesi dönüyor. Neden dışarıda kalan pozitifler de kümeye giriyor (:227–228)? Kural neden `Edges` ile aynı, ayrı yazılmadı (:232)? |
| PositiveClusters.cs:233–235 | **Zaman notu.** Bir test pozitifi, kendi kararından **sonra** karar verilen bir pozitif üzerinden zincirle bağlanabilir. Bu neden bir gelecek sızıntısı değil? (Bölüm 2.7 ve soru S12.) |
| PositiveClusters.cs:262–311 | **`ToText`.** Çok üyeli kümedeki pozitif (:273–275). Üst satır küçük hücreyse küme sayısı ve boyut dağılımı yazılmıyor (:276–280). Çok üyeli küme sayısı 5'ten küçükse toplam küme sayısı da yazılmıyor (:283–287). Neden? (Tek üyeli küme sayısı = pozitif − çok üyelideki pozitif. Toplam da yazılırsa çok üyeli küme sayısı çıkarmayla bulunurdu.) |
| PositiveClusters.cs:288–294 | Boyut dağılımı `CompositionText` ile: Hafta 7'deki tümleyen kuralı. |
| PositiveClusters.cs:307–309 | **"Değişir mi: evet/hayır".** Bu satır küçük hücre kuralına bilerek bir istisna. Kim onayladı, neden yalnızca pozitifler için? ([DECISIONS.md](../DECISIONS.md), 2026-11-25 madde 1.) |
| [NetworkAnalysisTests.cs:39–46](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs) | Ad gövdesi örnekleri: `fx99` neden `null`? |
| NetworkAnalysisTests.cs:52, :70, :86 | CDN IP'si hiç bağ kurmuyor, CDN dışı IP kuruyor. Aynı blok yalnızca iki IP'nin de ASN'i bilinen ve CDN dışı olduğunda bağlıyor. Aynı CDN bloğu farklı IP'lerle bile bağlamıyor. |
| NetworkAnalysisTests.cs:101, :178 | Sertifika ve ad gövdesi kenarları. Birden çok bültene yayılan küme. `MovedIfUsedInSplit = 1`. Girdi sırasından bağımsızlık. |
| NetworkAnalysisTests.cs:211 | Karardan sonra bilinen sertifika hiç kenar üretmiyor. |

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
| [EvaluationRunner.cs:51–52](../../src/Fraud.Evaluation/Running/EvaluationRunner.cs) | `Sensitivity` özelliği. İleriye dönük testte neden yok? ([AfterAndSensitivityTests.cs:315–325](../../tests/Fraud.Evaluation.Tests/AfterAndSensitivityTests.cs)) |
| EvaluationRunner.cs:102–105 | Satır recall'un hemen altına basılıyor. |
| EvaluationRunner.cs:354–359 | `ClusterSensitivity`: çıkarılan sayı, çıkarılmış recall, ağ kenarı kullanıldı mı, site sayısı kuralı yüzünden kenar kurmayan sertifikalar. |
| EvaluationRunner.cs:374–380 | `Run` isteğe bağlı bir `networkProfileOf` alıyor. `withSensitivity: false` yalnızca ablasyon için (:396–399). |
| EvaluationRunner.cs:435–440 | Rapor `with { ... }` ile iki ek alanla kopyalanıyor (Hafta 7 rehberi 2.14, not 1). |
| EvaluationRunner.cs:443–466 | **`SensitivityOf`.** Eşik ve tahminler **değişmiyor** (:444). Bütün pozitifler kümeleniyor (:453–454). Ayar pozitifleri (:455). Ağ profili yoksa boş profil (:456): Ağ kenarı yok, sertifika ve ad gövdesi kenarları var. Çıkarılan test pozitifleri (:460), küçültülmüş test kümesi (:461). Kontroller neden çıkarılmıyor (:445)? Recall aynı tahminlerle ama ayrı bir tohum ekiyle (`"|sensitivity"`, :464) hesaplanıyor. Neden ayrı tohum? |
| EvaluationRunner.cs:232–276 | **`SensitivityText`, küçük hücre mantığı.** İki satır yan yana basıldığı için okuyan çıkarma yapabilir: birim farkı = çıkarılan sayı, isabet farkı = çıkarılanların isabeti. Bu yüzden ikinci satır ancak şunların hepsi sağlanırsa yazılıyor (:254–255): çıkarılan sayı en az 5, kalan en az 5, çıkarılanların isabet hücresi (isabet ve tümleyeni) en az 5, iki recall'un kendi hücresi de küçük değil. Çıkarılanların hücresi (:252) hiçbir yerde basılmıyor, yalnızca denetim için kuruluyor. Kalan küçükse çıkarılan sayısı da "-" (:263). Neden? (Toplam test pozitifi zaten basılı.) |
| EvaluationRunner.cs:264–273, :290–299 | Fark ve hüküm yalnızca ikinci satır yazıldıysa basılıyor. Hüküm yalnızca bülten aralığından geliyor (Bölüm 2.13 B). |
| [AfterAndSensitivityTests.cs:147–176](../../tests/Fraud.Evaluation.Tests/AfterAndSensitivityTests.cs) | 10 test pozitifi ayardaki bir pozitifle aynı sertifikada. Ana sonuç neden değişmiyor (50/100)? İkinci satır neden 45/90? |
| AfterAndSensitivityTests.cs:275–289 | Yalnızca 3 test pozitifi bağlı. İkinci satır neden gizli? "/97" neden metinde olmamalı? |
| AfterAndSensitivityTests.cs:291–313 | Ortak sertifika test pozitifinin kararından **sonra** bilindiyse bağ yok. |

**Zincirle bağlanma (mülakatta sorulur).** Üç pozitif düşün: A (ayar, karar Ocak), T (test, karar Mart), L (karar Haziran). T ile A hiçbir anahtarı paylaşmıyor. Ama T, kendi kararından önce Y sertifikasını taşıyordu. L de kendi kararından önce hem Y'yi hem X'i taşıyordu. A da kendi kararından önce X'i taşıyordu. Kenarlar: T–L (Y üzerinden), L–A (X üzerinden). Birleşim-bul T'yi A'nın kümesine koyar. T, Haziran'da karar verilen L üzerinden bağlandı. Bu bir gelecek sızıntısı mı? Hayır, çünkü:

1. Her anahtar, sahibinin **kendi** karar gününden önce bilinenle üretildi. T'nin Y'yi bildiği an Mart'tan önce. Hiçbir pozitif kendi kararından sonraki bir kaydı kullanmadı.
2. Küme, bir tahmin girdisi değil. Hiçbir sinyal, eşik ya da tahmin bu kümeyi görmüyor. Küme yalnızca "bu test pozitifi ile ayardaki pozitif aynı operatöre mi ait?" sorusunun cevabı ve yalnızca duyarlılık satırında, hangi test pozitifinin **çıkarılacağını** seçmek için kullanılıyor.
3. Bu yön tutucu: Daha çok bağ, daha çok test pozitifinin çıkarılması demek. Sızıntı tahmini abartılır, küçültülmez.

Bunun için L'nin ayarda ya da testte olması gerekmiyor. Dışarıda kalan bir pozitif de köprü olabilir. Bu yüzden bütün pozitifler kümeleniyor (PositiveClusters.cs:227–228, EvaluationRunner.cs:453–454).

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
| NetworkCommands.cs:100–127 | **`AfterSection`.** Pencere yoksa yalnızca "-" (:111–116). Pencere tarihleri ve kural yazılıyor (:118–122). ASN ve portun pencereyle sınırlı olmadığı açıkça yazıyor (:121). Hesap `index.ProfileAfter(s, window)` ile ve `seedScope: "after|"` ile (:124). Sınır notları `DnsAfter` ve `IpAfter` (:125). Penceresi olmayan birim neden "kayıt yok" sayılmıyor, tabana girmiyor? |
| [EvaluationCommands.cs:150–160](../../src/Fraud.Collectors/Evaluation/EvaluationCommands.cs) | `eval-run` ağ verisini duyarlılık satırı için okuyor. Aynı yükleyici, aynı `ProfileOf`: her pozitif yalnızca kararından önce sorgulanmış kaydı görüyor. CDN listesi ya da IP süzgeci verilmezse ne olur? (Ağ kenarı yok. Rapor bunu yazıyor: EvaluationRunner.cs:257–258.) |
| EvaluationCommands.cs:135–141 | Ablasyon yolu ağ verisi almıyor. Bu satırı etkiliyor mu? (Hayır. Ablasyon duyarlılığı artık hiç hesaplamıyor: [Ablation.cs:69–71](../../src/Fraud.Evaluation/Running/Ablation.cs).) |
| [NetworkDescribeTests.cs:48, :148, :212](../../tests/Fraud.Integration.Tests/Evaluation/NetworkDescribeTests.cs) | Komut yalnızca toplu sayı basıyor, görünüm anına ve küçük hücreye uyuyor. "Sonra" bölümü ayrı, etiketli ve tek ortak pencere kullanıyor. Yapılandırma yoksa hiçbir şeye dokunulmuyor. |

### 2.10 Kontrol kurulumunda erken çakışma denetimi: `ControlCommands.cs`

| Yer | Soru |
|---|---|
| [ControlCommands.cs:545–574](../../src/Fraud.Collectors/Control/ControlCommands.cs) | **`RefuseIfBuiltAsync`.** İki denetim: (1) veritabanında bu grup ve hafta kurulmuş mu (:557–561), (2) dört dosyadan biri var mı (:563–573). Neden dosya denetimi de? (Veritabanında kayıt yokken dosya kalmış olabilir: yarıda kalmış eski bir deneme ya da başka makinede kurulan hafta.) |
| ControlCommands.cs:570–572 | Mesajda yalnızca taahhüt adı ve dosya türü. Alan adı yok. |
| ControlCommands.cs:576–587 | Taahhüt adı ve dört dosya: liste, taahhüt açıklaması, açık taahhüt, manifest. |
| ControlCommands.cs:113, :166, :316, :367; [G2Wikidata.cs:243, :345](../../src/Fraud.Collectors/Control/G2Wikidata.cs) | Her kurucu bunu **ilk** sorgudan önce çağırıyor. Önceden çakışma yaklaşık 600 sertifika kaynağı sorgusundan sonra görülüyordu. Bunun bedeli neydi? (Kaynağa gereksiz yük, Kural 2'deki "düşük hız" ilkesi.) |
| ControlCommands.cs:656–686 | **Liste silme.** Liste dosyası `CreateNew` ile yazılıyor (:659, `WriteNewAsync` :726–730). Taahhüt adımı istisna fırlatırsa (:669–675) ya da sıfırdan farklı kod dönerse (:677–683) liste dosyası siliniyor. Neden? (Taahhütsüz bir liste sonradan "taahhüt edilmiş" sanılabilirdi ve aynı adla yeniden kurmayı engellerdi.) Silmek neden başka bir kurulumun dosyasına dokunmuyor (:679)? |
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
| [status.sh:6–20](../../deploy/linux/status.sh) | Çıkış kodları: 0 temiz, 1 uyarı ya da beklenmeyen port, 2 uyarı hattı kör, 3 konteyner sorunu. Öncelik 2 > 3 > 1. Kurulum `network`'ü durdurmayı **gerektirmiyor** (:14–16). Öyleyse istisna neden duruyor? (Yalnızca eski alışkanlıkla elle durdurulmuş servis için.) |
| status.sh:102–120 | **`control_build_running`.** Yalnızca komutu `control-build-*` ya da `control-g3a-trial` olan `tools` konteyneri sayılıyor (:114–117). Başka bir compose projesinin `tools` konteyneri neden sayılmamalı? Anlaşılamazsa "hayır" dönüyor. Bu neden güvenli taraf? (Durmuş network yine sorun sayılır.) |
| status.sh:127–160 | **`--ensure-network`, güvenlik ağı.** `network` durmuşsa ve kurulum çalışmıyorsa servisi başlatıyor. Zamanlayıcı 15 dakikada bir çağırıyor. `restart: unless-stopped` neden yetmiyor? (Elle durdurulmuş konteyneri bilerek başlatmaz.) |
| status.sh:197–211 | Yalnızca `network:exited` ve `network:created` affediliyor, o da yalnızca kurulum çalışırken. Sağlıksız ya da hiç olmayan `network` yine kod 3. |
| status.sh:213–218 | Özet "bilgi:" diye yazıyor, çıkış kodu değişmiyor. |
| [StatusCheckTests.cs:106, :116, :126, :143, :155, :167, :177](../../tests/Fraud.Integration.Tests/Monitoring/StatusCheckTests.cs) | Kurulum çalışıyor ve network durmuş → temiz + bilgi. Kurulum yok → konteyner sorunu. Network sağlıksız ya da başka bir servis durmuş → yine sorun. Başka bir `tools` komutu kurulum sayılmaz. `--ensure-network` ne zaman başlatır, ne zaman dokunmaz? |

### 2.13 2026-12-25 ve 26'da değişen kurallar

A, B ve C'nin kararları hiçbir sinyal ya da ağ sonucu görülmeden verildi. Her parçayı oku, kodu aç, sonra Bölüm 5'teki S21–S30'u cevapla. Örneklerdeki sayılar uydurmadır.

**A. Ortak sertifika kenarı ve 10 site sınırı.** Oku: `PositiveClusters.MaxCertificateSites`, `Edges` ve `SkippedText` ([PositiveClusters.cs](../../src/Fraud.Evaluation/Clustering/PositiveClusters.cs)), test `Shared_certificate_links_only_up_to_ten_known_sites` ([NetworkAnalysisTests.cs](../../tests/Fraud.Evaluation.Tests/NetworkAnalysisTests.cs)).

Bir barındırma firması ilgisiz müşterilerini tek sertifikada toplayabilir. Bu sertifika "aynı operatör" demek değildir. Sayılan şey DNS adı değil, **ayrı site** (kayıtlı alan adı) sayısıdır. Kural:

| Bilinen site sayısı | Kenar | Sayaç |
|---|---|---|
| 10 | kurulur (10 dahil) | – |
| 11 | kurulmaz | `OverSiteLimit` |
| bilinmiyor (`null`) | kurulmaz | `UnknownSiteCount` |

- Sayaçlar yalnızca en az iki pozitifte görülen sertifikaları sayar. Tek pozitifteki sertifika zaten kenar kuramazdı.
- **Neden DNS adı değil?** `www.ornek.example`, `mail.ornek.example` ve `*.ornek.example` üç ad ama tek sitedir. Ad sayılsaydı, tek operatörün 11 alt adlı sertifikası elenir ve gerçek bir bağ kaçardı.
- **Tam sayı nereden geliyor?** crt.sh araması yalnızca sorguladığımız alan adına uyan adları verir. Gerçekte 100 siteli bir sertifikada biz 2 site görebiliriz. Bu yüzden `collect-shared-san` komutu ortak sertifikanın kendisini indirir ve sayıyı oradan okur ([SharedSanCollector.cs](../../src/Fraud.Collectors/CrtSh/SharedSanCollector.cs), [SanNameCounter.cs](../../src/Fraud.Collectors/CrtSh/SanNameCounter.cs)). Yalnızca sayı saklanır, adlar saklanmaz: Listede SPK kararı olmayan siteler olabilir (Kural 4).
- **Kalan sınırlar:** 10 sayısı sağduyudan gelir. Ortak barındırmada her müşterinin alt adı ayrı site sayılır. Sayısı okunamayan sertifika kenar kurmaz, gerçek bir bağ kaçabilir.
- Kenar kaçarsa daha az test pozitifi çıkarılır. O zaman duyarlılık satırı bir sızıntıyı görmeyebilir. Fazla kenar ise fazla çıkarmaya yol açar.

**B. Hüküm yalnızca bülten aralığından.** Oku: [EvaluationRunner.cs:240–244, :252–273, :281–299](../../src/Fraud.Evaluation/Running/EvaluationRunner.cs), test [AfterAndSensitivityTests.cs:183, :210, :227](../../tests/Fraud.Evaluation.Tests/AfterAndSensitivityTests.cs).

Ölçüt: İki recall'un %95 bülten aralıkları örtüşmüyorsa "grup sızıntısı var", örtüşüyorsa "grup sızıntısı bu ölçütle görülmedi". Örnek:

| | Bütün | Çıkarılmış | Örtüşme |
|---|---|---|---|
| Bülten aralığı | [%30, %60] | [%25, %50] | var |
| Küme aralığı | [%44, %52] | [%30, %40] | yok |

Hüküm: "bu ölçütle görülmedi". Küme aralığı tersini söylüyor, ama yalnızca bilgidir ve ona hüküm yazılmaz. İki hüküm yazılsaydı, sonuca bakıp hoşumuza gideni seçebilirdik. "Görülmedi", "sızıntı yok" demek değildir. İkinci küme birincinin alt kümesidir, bu yüzden ölçüt farkı görmekte tutucudur (:287–288).

**Fark ne zaman yazılmaz?** Bütün: 12/100. Çıkarılan 20 pozitifin 9'u yakalanmış. Kalan: 3/80. Çıkarılanların hücresi (9 ve 11) küçük değil, ama kalan recall küçük: 3 < 5. "Fark 8,25 yüzde puanı" yazılsaydı: %12 − %8,25 = %3,75, 80 birimde 3. Gizli sayı bulunurdu. Bu yüzden ikinci satır, fark ve hüküm birlikte susar. Hüküm yerine "uygulanmadı" yazar.

Kod ilk recall'un hücresini de denetliyor (:255). Geçerli sayılarda bu ek bir emniyettir: İlk recall'da isabet ya da kaçan 5'ten küçükse, onun parçası olan çıkarılanlarda da küçüktür.

**C. G3 yalnızca betimleyici.** Oku: [MetricsCalculator.cs:31–37, :102–107, :169–171](../../src/Fraud.Evaluation/Metrics/MetricsCalculator.cs), [EvaluationRunner.cs:172–173, :198–201](../../src/Fraud.Evaluation/Running/EvaluationRunner.cs), test [MetricsTests.cs:88, :114, :123](../../tests/Fraud.Evaluation.Tests/MetricsTests.cs).

G3'e üç haftada yalnızca 5 ad seçilebildi. Bu yüzden oran hiç **üretilmiyor**: `Rate`, aralık, precision ve günlük alarm `null`. Raporun gizlemesi yetmezdi, çünkü ablasyon gibi başka bir çıktı aynı oranı basabilirdi. Ham sayı duruyor. Örnek: 12 üye, 5 alarm → "üye=12, alarm=5; oran hesaplanmaz…". 40 üye, 2 alarm → "üye=40, alarm=<5; …". Kural gruba bağlı, sayıya değil: G3 100 üyeye çıksa da oran kendiliğinden geri gelmez. Ana yanlış alarm ölçüsü G4'tür.

**D. Çıkarma yoluyla küçük hücre.** Oku: [NetworkDescription.cs:52–56, :190–222, :233–261, :376–383](../../src/Fraud.Evaluation/Network/NetworkDescription.cs), test [NetworkResidualTests.cs:20, :33, :43, :52, :66, :80, :91, :100](../../tests/Fraud.Evaluation.Tests/NetworkResidualTests.cs).

*`HiddenByRemainder`.* SERVFAIL, NXDOMAIN, "yalnız CDN" ve "CDN dışında" birbirini dışlar. Taban da yazılı. Örnek: taban 50, SERVFAIL 7, NXDOMAIN 12, yalnız CDN 14, CDN dışında 14. Toplam 47, kalan 3. Hiç yazmadığımız "diğer" grubun 3 olduğu bulunur. Kural:

1. Kalan 5 ya da daha büyükse hiçbir şey gizlenmez.
2. Kalan 5'ten küçükse, kalan en az 10 olana kadar sabit sırayla satır gizlenir: SERVFAIL, NXDOMAIN, yalnız CDN, CDN dışında. Örnekte SERVFAIL gizlenir, kalan 3 + 7 = 10 olur ve durulur.

Neden 10? Gizlenen satır en az 5'tir. Yeni kalan 6 olsaydı "5 + 1" diye neredeyse çözülürdü. Sıra neden sabit? Sonuca bakıp satır seçmeyelim.

*`ListableAsns`.* Bir ASN'in yazılması için: tabanda sayısı ve tümleyeni en az 5 olmalı; geçtiği her üst satırda da (CDN dışında, yalnız CDN) öyle olmalı; üst satırda yazılan ASN'lerin hiçbirinde olmayan en az 5 birim kalmalı. Örnek: CDN dışında 20 birim var. ASN A 10, ASN B 8, ASN C 2 birim. A ve B yazılsaydı kalan 2 bulunurdu. En küçüğü (B) çıkar, yalnızca A yazılır, kalan 10. Kalanın 0 olması da küçüktür.

*Pay gizliyse HHI de gizli.* Örnek: 30 birimin 27'si en büyük 3 ağda. Tümleyen 3 < 5, pay yazılmaz. HHI yazılsaydı, birim ve ağ sayısı bilinirken dağılım çoğu kez geri hesaplanabilirdi.

*Bu koruma tek rapor içindir.* İki raporun farkı yine tek bir siteyi gösterebilir. Bu yüzden ağ raporu yalnızca bir kez yayımlanır (DECISIONS, 2026-12-26).

**E. Yükleyicide site sayısı.** Oku: `LoadAsync` içindeki `siteCountOf` ve `KnownSiteCount` ([EvaluationDataLoader.cs](../../src/Fraud.Collectors/Evaluation/EvaluationDataLoader.cs)), test `Certificate_site_count_is_exact_or_a_bound_over_ten_or_unknown` ([EvaluationLoaderTests.cs](../../tests/Fraud.Integration.Tests/Evaluation/EvaluationLoaderTests.cs)).

Üç durum var:

1. Tam sayı okunmuş: o kullanılır.
2. Tam sayı yok, ama bildiğimiz adlar zaten 10'dan fazla ayrı siteye ait: bu alt sınır kullanılır. Gerçek sayı daha da büyüktür, "çok siteli" kesindir.
3. İkisi de değil: `null`, "bilinmiyor". "Az siteli" diye varsaymayız.

Ön sertifika ile son sertifika crt.sh'te iki ayrı satırdır ama aynı veriliştir. Alt sınır bütün satırların **birleşiminden** gelir. Örnek: ön satırda {a, b, c} siteleri, son satırda {c, d}. Birleşim 4. Toplama 5 derdi (c iki kez), en büyük satır 3 derdi.

**Bugün okunan sayı geçmişe neden sızmıyor?** Ad listesi imzalı sertifikanın içindedir ve değişmez. Sertifika verildiği gün de aynıydı. Bu yüzden `KnownAt` sertifikanınki olarak kalır.

**F. Kurulum kilidi bekler, `network` durdurulmaz.** Oku: [SourceLockWait.cs:10–33, :52–87](../../src/Fraud.Collectors/Control/SourceLockWait.cs), [ControlCommandLine.cs:39–63](../../src/Fraud.Collectors/Control/ControlCommandLine.cs), test [SourceLockWaitTests.cs:17, :34, :47, :99](../../tests/Fraud.Integration.Tests/Network/SourceLockWaitTests.cs).

Eskiden kurulum kilidi bir kez deniyor, alamazsa çıkıyordu. Bu yüzden `network` elle durduruluyordu. Bir kez yeniden başlatılması unutuldu ve 3,5 hafta DNS ölçülmedi. Kilit kaynak başınadır: `network` crt.sh kilidini yalnızca kendi crt.sh turunda tutar. Artık G3, G4b ve G3a komutları bekliyor: en çok 6 saat, dakikada bir deneme, 15 dakikada bir bilgi satırı. Örnek: `network`'ün turu 40 dakika sonra bitecek. Kurulum yaklaşık 40 dakika bekler ve başlar. `--lock-wait-minutes 30` verilseydi süre dolar, komut hiç sorgu atmadan 75 koduyla çıkardı. Kurulum kilidi tutarken `network`'ün crt.sh turu atlanır, DNS, RIPEstat ve InternetDB turları sürer.

---

## 3. Elle hesaplama alıştırmaları

Cevaplar en altta.

**B1. DNS sonucu.** Bir birimin görünüm anından önceki son ölçüm gününde dört A/AAAA cevabı var: SERVFAIL, NOERROR boş (NoData), NXDOMAIN, zaman aşımı. Hangi `DnsState` seçilir? Aynı gün bir de başarılı A cevabı (IP 198.51.100.5) olsaydı? IP listesine hangi cevaplardan IP girer?

**B2. HHI.** Dört birim: birinci `[a]`, ikinci `[a]`, üçüncü `[a, b]`, dördüncü `[c]`. Ağırlıkları, payları, HHI'yi ve en büyük 3 ağın payını hesapla. Bu satır raporda yazılır mı? (İpucu: NetworkDescription.cs:372.)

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
- **CDN listesi sınırlı.** Listede olmayan büyük barındırıcılar "CDN dışı" sayılıyor ([NetworkDescription.cs:398](../../src/Fraud.Evaluation/Network/NetworkDescription.cs)). Böyle bir barındırıcının /24'ü ilgisiz siteleri "aynı ağ" diye bağlayabilir.
- **"Sonra" bölümünde ASN ve port pencereyle sınırlı değil** ([NetworkProfile.cs:145–146](../../src/Fraud.Evaluation/Network/NetworkProfile.cs)). DNS bütün gruplar için aynı haftada ölçülüyor, ama bir IP'nin InternetDB kaydı karardan sonraki herhangi bir haftadan gelebilir. "Aynı ölçüm dönemi" kuralı tam olarak yalnızca DNS için geçerli.
- **Ad gövdesi kaba bir kural.** Birebir eşitlik ama genel bir kelime (ör. yalnızca bir finans terimi ve rakam) ilgisiz iki operatörü bağlayabilir. Duyarlılık satırı için bu tutucu yöndedir (daha çok çıkarılır). `MovedIfUsedInSplit` ise bu yüzden abartılı çıkabilir.

### 4.2 Kodda ya da kararda açık noktalar (kod tarafına iletilecek)

1. **"Fark büyük" için sınır yazılmamıştı.** KAPANDI. Ölçüt artık bülten aralıklarının örtüşmesi (DECISIONS 2026-11-30 ve 2026-12-25 karar 3). Bölüm 2.13 B.
2. **Paylaşılan sertifika bağ kuruyordu.** KAPANDI, 2026-12-26. 10'dan fazla ayrı siteli sertifika kenar kurmuyor ve sayı sertifikanın kendisinden okunuyor. Komutun gerçek veriyle çalıştırılması gerekiyor. Bölüm 2.13 A.
3. **Her `tools` konteyneri kurulum sayılıyordu.** KAPANDI, 2026-12-25. Betik artık konteynerin komutuna bakıyor ([status.sh:102–120](../../deploy/linux/status.sh)).
4. **"Sonra" bölümünde ASN ve port farklı haftalardan.** Metin düzeltildi, 2026-12-25: Bölüm başı ve her IP satırı bunu söylüyor ([NetworkDescription.cs:402–407](../../src/Fraud.Evaluation/Network/NetworkDescription.cs)). Kural aynı, yani 4.1'deki sınır sürüyor.
5. **Ablasyon duyarlılığı ağsız hesaplıyordu.** KAPANDI, 2026-12-25. Ablasyonda hiç hesaplanmıyor ([Ablation.cs:69–71](../../src/Fraud.Evaluation/Running/Ablation.cs)).
6. **10 sınırı DNS adını sayıyordu.** KAPANDI, 2026-12-26. Artık ayrı site sayılıyor. Bölüm 2.13 A.
7. **G3 satırı "neden küçük" sorusunu cevaplamıyordu.** KAPANDI, 2026-12-26. Metin nedeni de yazıyor (`DescriptiveOnlyText`).
8. **Bir testteki örnek imkânsızdı.** KAPANDI, 2026-12-26. Örnek artık geçerli: bütün 88/100, çıkarılan 11/20, kalan 77/80.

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
- **S20.** Kontrol kurulumu için `network` servisini durdurmak gerekiyor mu? `status.sh --check` kurulum sırasında durmuş `network`'ü neden yine de sorun saymıyor? `--ensure-network` ne işe yarıyor?
- **S21.** (2.13 A) Üç ortak sertifikanın bilinen site sayıları 10, 11 ve `null`. Hangisi kenar kurar? Ötekiler hangi sayaca girer?
- **S22.** (2.13 A) Bir sertifikada 14 DNS adı var, hepsi tek sitenin alt adları. Kenar kurar mı? Tam sayısı okunamamış, arama sonucunda 3 site görünen bir sertifika kurar mı?
- **S23.** (2.13 B) Bülten aralıkları [%40, %60] ve [%35, %40]. Küme aralıkları [%46, %54] ve [%33, %41]. Hüküm ne? Neden tek hüküm var?
- **S24.** (2.13 B) Bütün recall 14/100. 30 pozitif çıkarılıyor, bunların 10'u yakalanmış. İkinci satır, fark ve hüküm yazılır mı? Fark yazılsaydı ne bulunurdu?
- **S25.** (2.13 C) G3'te 60 üye ve 9 alarm var. Raporda ne yazar? Oran neden raporda gizlenmek yerine hesaplayıcıda hiç üretilmiyor?
- **S26.** (2.13 D) Taban 40. SERVFAIL 6, NXDOMAIN 8, yalnız CDN 10, CDN dışında 14. Hangi satırlar gizlenir?
- **S27.** (2.13 D) CDN dışında 25 birim var: ASN A 12, ASN B 9, ASN C 4. Hepsi tek ağlı, taban 80. Hangi ASN'ler yazılır? Ayrıca: Pay gizliyken HHI neden yazılmıyor?
- **S28.** (2.13 E) Tam sayı okunamadı. Ön sertifika satırında 7, son sertifika satırında 6 ayrı site var, 2'si ortak. Site sayısı kaç? Bu sertifika kenar kurar mı?
- **S29.** (2.13 E) Sayı bilinmiyorsa neden 0 değil `null`? 0 yazılsaydı küme kuralında ne olurdu? Sayıyı bugün okumak neden gelecek sızıntısı değil?
- **S30.** (2.13 F) Kurulum başladığında `network` crt.sh turunda. Ne olur? Süre dolarsa ne olur? `network`'ü durdurmanın bedeli neydi?

---

## Cevaplar

### Alıştırmalar

**B1.** Sıra: NxDomain (3) < NoData (4) < ServerFailure (5) < OtherError (6). En küçük sayı NxDomain, sonuç `NxDomain`. Başarılı bir A cevabı da olsaydı `Resolves` (1) kazanırdı. IP listesine yalnızca `StateOf == Resolves` olan cevapların IP'leri girer (NetworkProfile.cs:177–179). Yani yalnızca 198.51.100.5.

**B2.** Ağırlıklar: a = 1 + 1 + 0,5 = 2,5. b = 0,5. c = 1. n = 4. Paylar: 0,625, 0,125, 0,25. HHI = 0,390625 + 0,015625 + 0,0625 = **0,46875**. En büyük 3 ağ = hepsi, pay = 4 / 4 = 1,0. Raporda yazılmaz: n = 4 < 10 ve farklı ağ = 3 < 5. Yalnızca "farklı ağ=<5 (az birim ya da az ağ: pay ve HHI yazılmaz)" yazar.

**B3.** (a) `v4:cb0071` (203 = cb, 0 = 00, 113 = 71). (b) `v4:cb0071`. (c) `v4:cb0072`. (a) ile (b) aynı /24'te. İkisinin de RIPEstat kaydı yoksa `CdnOrCloud == null` olur ve hiç anahtar üretilmez (PositiveClusters.cs:131). Bağ kurulmaz.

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

**S8.** Herfindahl-Hirschman endeksi: payların karelerinin toplamı. 1 = hepsi tek ağda, 0'a yakın = çok dağınık. Çok IP'li bir site tek başına bir ağı büyük göstermesin diye her birim toplam 1 ağırlık taşıyor. Dört kapı: payda satırı küçük hücre değil, veri var, en az 10 birim ve en az 5 farklı ağ, en büyük k ağın birim karşılığı ve tümleyeni en az 5. Son kapı kapalıysa hem pay hem HHI "-" yazılır.

**S9.** Bootstrap tohumuna eklenen bölüm adı. "Sonra" bölümünde `"after|"`, böylece iki bölüm aynı rastgele diziyi paylaşmaz ve aralıkları birbirine bağlı olmaz. Sinyal bölümünde boş, çünkü eski tohumlar aynen kalsın. Bu bölüm eklenmeden önceki çıktılar bayt bayt aynı kalır.

**S10.** Ortak sertifika (veriliş kimliği, bilinen ayrı site sayısı en çok 10), ad gövdesi, ortak ağ (aynı IP ya da aynı /24, /48). CDN IP'si binlerce ilgisiz siteyi paylaşır. Bağ kursaydı her şey tek kümeye düşerdi. ASN'i bilinmeyen IP'nin CDN olup olmadığını bilmiyoruz, bu yüzden bağ kurmuyoruz. `|cdn` eki anahtarı ayırır: İki taraf aynı IP'yi farklı günlerin RIPEstat kaydıyla biri CDN, biri CDN dışı görürse bağ kurulmaz.

**S11.** Soldaki etiket, `Fold` ile katlanır (punycode, Türkçe harf, küçük harf), rakamlar ve uçtaki tireler atılır. Birebir eşitlik, çünkü benzerlik puanı yeni bir eşik ister. O eşik de sonuca bakılarak ayarlanmaya açıktır. En az 5 karakter, çünkü kısa gövdeler ilgisiz pek çok adı bağlardı. Rakamdan ibaret adlar boş gövde verir ve hiçbir şeyi bağlamaz. Sayı marka listesindeki sınırla aynı.

**S12.** Hayır. (1) Her anahtar, sahibinin kendi karar gününden önce bilinen kayıtla üretildi. Hiçbir pozitif kendi kararından sonraki bir bilgiyi kullanmadı. (2) Küme bir tahmin girdisi değil. Sinyal, eşik ve tahminler onu hiç görmüyor. Yalnızca "bu test pozitifi ayardaki bir pozitifle aynı operatöre mi ait" sorusunu cevaplıyor ve duyarlılık satırında hangi test pozitifinin çıkarılacağını seçiyor. (3) Yön tutucu: Daha çok bağ daha çok çıkarma demek, yani sızıntı abartılır, gizlenmez. Köprü pozitif ayarda ya da testte olmak zorunda değil. Bu yüzden bütün pozitifler kümeleniyor.

**S13.** Zamana göre bölme önceden kayıtlı ve onaylı. Kümeleri bölmeye vermek, bölme kuralını sonuçlar yaklaşırken değiştirmek olurdu (DECISIONS 2026-11-25 madde 2). Bunun yerine duyarlılık satırı: aynı eşik ve tahminlerle iki recall. `MovedIfUsedInSplit`, kümeler bölmeye verilseydi bölmesi değişecek pozitif sayısını veriyor. Bölmenin kendisi değişmiyor. Bu sayı yalnızca Kadircan'ın karar vermesi için var.

**S14.** Çıkarılan sayı 5'ten küçükse, kalan 5'ten küçükse, çıkarılanların isabet hücresi (isabet ya da tümleyeni) 5'ten küçükse ya da iki recall'dan birinin kendi hücresi küçükse. Bu durumda fark ve hüküm de yazılmaz. Çıkarılanların hücresi basılmıyor, ama iki satır yan yana olduğu için okuyan onu çıkarma yaparak bulabilirdi: birim farkı ve isabet farkı. Bu yüzden denetleniyor.

**S15.** Sonuç ekleme sırasından bağımsız olsun. Aynı veri her makinede ve her çalıştırmada aynı küme kimliklerini versin. Küme kimliği böylece "kümedeki en küçük birim kimliği" olur. Yol sıkıştırma yalnızca hız içindir. Kökü değiştirmez, yalnızca köke giden yolu kısaltır.

**S16.** Düz UDP/TCP cevabını servis sağlayıcı değiştirmiş olabilir. IP kaynaklarına da yalnızca DoH IP'leri gidiyor, kural aynı kalsın. Engel IP'si barındırma bilgisi değil, bütün engelli siteleri tek "ağ"da toplardı. Herkese açık olmayan adresler (127.0.0.1, 10.x) park edilmiş pek çok ilgisiz adda ortaktır. Bağlasalardı ilgisiz adlar tek kümeye düşerdi.

**S17.** Kayıttaki işaret toplama günündeki listeyle yazıldı. Liste sonradan genişlerse eski satır güncellenmez. İkisinden biri "CDN" diyorsa CDN sayılıyor. Önlenen hata: CDN IP'si üzerinden sahte "aynı ağ" bağı. İzin verilen hata: Gerçek bir bağ kaçabilir. Ölçüm dürüstlüğü için sahte bağ daha kötü, çünkü sızıntıyı ve küme boyutunu şişirir.

**S18.** Önceden çakışma yaklaşık 600 sertifika kaynağı sorgusundan sonra görülüyordu. Kaynağa gereksiz yük ve boşa zaman. Şimdi veritabanı ve dört dosya ilk sorgudan önce denetleniyor. Taahhüt başarısız olursa liste siliniyor, çünkü taahhütsüz bir liste sonradan "taahhüt edilmiş" sanılabilirdi ve aynı adla yeniden kurmayı engellerdi. Dosyayı az önce `CreateNew` ile bu süreç yazdığı için silmek başka bir kurulumun dosyasına dokunmaz.

**S19.** Hatada kaç satır olduğu bilinmiyor. 0 yazmak hatayı "boş cevap" gibi gösterirdi. Başarı kuralı değişmedi, çünkü deneme bir kez yapıldı. Kuralı sonradan değiştirmek sonucu değiştirmek olurdu. Satır sayısı yalnızca ileride "boş cevap" ile "hedef ayda sertifika yok" ayrımı için kayda geçiyor.

**S20.** Hayır, 2026-12-25'ten beri gerekmiyor. Kurulum crt.sh kilidini bekliyor, `network` çalışmaya devam ediyor. İstisna yalnızca eski alışkanlıkla elle durdurulmuş servis için kaldı: Komutu `control-build-*` ya da `control-g3a-trial` olan bir konteyner çalışırken durmuş `network` "bilgi:" diye yazılır. Sağlıksız ya da hiç olmayan `network` yine sorundur. `net-describe` gibi başka bir komut kurulum sayılmaz. `--ensure-network` durmuş `network`'ü kurulum çalışmıyorsa yeniden başlatır ve 15 dakikada bir çağrılır. Böylece unutulan servis haftalarca kapalı kalmaz. Kalan zayıf yan: Kurulum sürerken gerçekten çökmüş bir `network` de "bilgi:" diye görünür, kurulum bitene kadar uyarı vermez.

**S21.** Yalnızca 10 siteli olan kenar kurar, sınır 10 dahil. 11 siteli `OverSiteLimit`'e, `null` olan `UnknownSiteCount`'a girer. Bilinmeyeni "az sitelidir" diye varsaymıyoruz.

**S22.** Birincisi kurar: 14 ad var ama 1 site, 1 ≤ 10. İkincisi kurmaz: 3 yalnızca alt sınır. Arama, sorguladığımız alan adına uyan adları verdi, gerçekte 100 site olabilir. Sayı "bilinmiyor" sayılır.

**S23.** Bülten aralıkları %40'ta değiyor. Değmek örtüşme sayılır: "grup sızıntısı bu ölçütle görülmedi". Küme aralıkları ayrık, ama hükme girmez. Tek hüküm var, çünkü iki hüküm yazılsaydı sonuca göre biri seçilebilirdi. Bülten aralığı sonuç görülmeden birincil seçildi.

**S24.** Kalan 4/70. İsabet 4 < 5, yani küçük hücre. Çıkarılanların hücresi 10/30 küçük değil, ama ikinci satır, fark ve hüküm yine yazılmaz. Fark yazılsaydı: %14 − %5,71 = 8,29 yüzde puanı. Okuyan %14'ten çıkarıp %5,71'i, 70 ile çarpıp 4'ü bulurdu.

**S25.** "üye=60, alarm=9; oran hesaplanmaz, çünkü grup küçük kaldı…" ve yanında nedeni. 60 üye olsa da oran yok, çünkü kural gruba bağlı. Hesaplayıcı üretseydi, raporun dışındaki bir çıktı (ablasyon, precision) oranı yanlışlıkla basabilirdi. Olmayan bir sayı sızmaz.

**S26.** Toplam 38, kalan 2 < 5. Önce SERVFAIL gizlenir: kalan 8. 8 < 10, NXDOMAIN de gizlenir: kalan 16. Durulur. İki CDN satırı yazılır.

**S27.** C tabanda 4 < 5, yazılmaz. A ve B tek tek uygun. İkisi yazılsa üst satırda 25 − 21 = 4 birim kalır, 4 < 5. En küçüğü (B) çıkar, yalnızca A yazılır, kalan 13. HHI, birim ve ağ sayısıyla birlikte dağılımı çoğu kez geri verir. Gizlediğimiz payı arka kapıdan açmış olurduk.

**S28.** 7 + 6 − 2 = 11. Bu bir alt sınır, ama 10'u aştığı için "çok siteli" kesindir ve kenar kurmaz. Ortak olan 4 olsaydı 9 çıkardı: o zaman sayı bilinmiyor olur, yine kenar kurmaz ama öteki sayaca girer.

**S29.** 0 ölçülmüş bir değer gibi görünürdü ve 0 ≤ 10 olduğu için kenar kurulurdu. `null` ise "bilinmiyor" sayacına girer ve kenar kurmaz. Sızıntı değil, çünkü ad listesi imzalı sertifikanın değişmez parçasıdır: Sertifika verildiği gün de aynı sayı okunurdu.

**S30.** Kurulum bekler: dakikada bir dener, 15 dakikada bir satır yazar. Tur bitince kilidi alıp başlar. Varsayılan 6 saat dolarsa hiç sorgu atmadan 75 koduyla çıkar. Durdurmanın bedeli: Servis yeniden başlatılmadı ve 3,5 hafta DNS ölçülmedi. DNS'in geçmişi yok, o haftalar geri alınamaz.
