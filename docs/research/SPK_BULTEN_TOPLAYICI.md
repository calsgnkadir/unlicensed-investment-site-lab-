# SPK bülten toplayıcısı: araştırma ve en küçük tasarım

Tarih: 25 Aralık 2026. Aşağıdaki bütün web erişimleri 2026-12-25 tarihlidir.

**İşaretler:** **[okundu]** sayfa ya da belge açılıp görüldü (liste sayfaları düz metne çevrilmiş haliyle görüldü, ham HTML incelenmedi). **[doğrulanmadı]** resmi kaynaktan doğrulanamadı. **[çıkarım]** gördüklerimden benim çıkardığım sonuç, resmi açıklama değil.

Bu belgede alan adı ve kişi adı yoktur.

## Önce bunu oku: veride iki eksik var

1. **2026/5 bülteni aslında var.** Liste sayfasında dosya adı `2026-5.docx.pdf`. Aşama 0 betiği yalnızca `2026-N.pdf` biçimini aldığı için bu bülteni atlamış, "listede yok" diye yazılmış. Bültende erişim engeli listeleri var (99/3 ve 99/4). Elle kaba sayımım yaklaşık 10-12 kayıtlı alan adı; veritabanıyla çakışmasını kontrol etmedim. [okundu: [2026/5](https://spk.gov.tr/data/697ba5458f95db0d00a003c6/2026-5.docx.pdf), [liste sayfa 3](https://spk.gov.tr/spk-bultenleri/2026-yili-spk-bultenleri?s=3)]
2. **2026-10-27'den sonra yeni karar var.** 2026/80 (13/11/2026) bülteninde bir erişim engeli listesi var (kaba sayımla 7 civarı kayıtlı alan adı). [okundu: [2026/80](https://spk.gov.tr/data/6af772b98f95db208cf81cc3/2026-80.pdf)]

2026/80'den 2026/92'ye kadar yayımlananlardan yalnızca 80, 90, 91 ve 92'ye baktım. 90, 91 ve 92'de internet sitesi engeli listesi yok. **81-89 taranmadı.**

2026/5, ayar bölümüne (2026/1-18) düşer. Eklemek ayar verisini değiştirir. Bu kararı Kadircan, hiçbir yeni sonuç görmeden vermeli ve `DECISIONS.md` dosyasına yazmalı. Benim önerim: eklensin, çünkü bu bir okuma hatası. Kilitli test daha önce çalıştıysa sonucu değiştirilmez, yalnızca eksik not edilir.

`docs/DATA_SOURCES.md` ve `docs/phase0/BULTEN_CIKARIM.md` içindeki "2026/5 yok" ifadesi yanlış. Bu görevde o dosyalara dokunmadım.

## 1. Bültenler nerede

| Konu | Bulgu |
|---|---|
| Ana sayfa | <https://spk.gov.tr/spk-bultenleri>. Yıl sayfalarına bağlantı veriyor (2026, 2025, geçmiş yıllar). [okundu] |
| Liste | <https://spk.gov.tr/spk-bultenleri/2026-yili-spk-bultenleri>, sayfalama `?s=2` ... `?s=4`, sayfa başına 30, en yeni üstte. [okundu] |
| Biçim | Bülten PDF. Liste sayfası HTML. HTML bülten, RSS ya da API bağlantısı görmedim. [okundu] |
| PDF adresi | `https://spk.gov.tr/data/{24 haneli onaltılık}/2026-{no}.pdf`. Tahmin edilemez, listeden okunur. [okundu] |
| Düzensiz adlar | `2026-5.docx.pdf`, `2026-87-.pdf`. Sayfa 3'te bir satır numarayı "2026-13" diye yazıyor. [okundu] |
| Son bülten | 2026/92, 22 Aralık 2026. [okundu] |
| E-posta aboneliği | <https://spk.gov.tr/bulten> ad, soyad, e-posta ve doğrulama kodu istiyor. Toplayıcı için kullanma. [okundu] |
| Yayın takvimi | Resmi bir takvim görmedim. [doğrulanmadı] Uygulamada düzensiz: 13 Kasım - 22 Aralık arasında 13 bülten, aynı güne iki bülten düşebiliyor. |
| Engellenen siteler için ayrı liste | SPK'nın [izinsiz faaliyet sayfasında](https://spk.gov.tr/yatirimcilar/izinsiz-sermaye-piyasasi-faaliyetleri) liste ya da indirme yok. [okundu] Başka yerde olup olmadığı [doğrulanmadı]. |
| 2027 sayfasının adresi | Henüz yok. Aynı kalıpta olacağı [doğrulanmadı]. Yeni yılın bağlantısını ana sayfadan oku. |

### Numara ve tarih

PDF'nin ilk sayfasında başlığın altında `2026/NN GG/AA/YYYY` yazıyor (okuduğum bültenlerin hepsinde). [okundu]

**Listedeki tarih ile PDF'deki tarih aynı olmayabilir.** 2026/91 için liste 16 Aralık, PDF 15/12/2026 diyor. Mevcut kural (karar tarihi = bültenin ilk sayfasındaki tarih) korunmalı. Liste tarihi ayrıca saklanmalı.

### "Erişim engeli" bölümü nerede

Sabit bir bölüm harfi yok. Yaptırım bölümü 2026/77'de "A", 2026/80'de "C". 2026/91'de iki ayrı "E" bölümü var. **Harfe ya da sayfa numarasına güvenme.** [okundu]

Gördüğüm yer: "Suç duyurusu, idari para cezası ile diğer yaptırım ve tedbirler" bölümü, "Diğer Yaptırım, Tedbir ve İşlem Yasakları" alt başlığı. Bir paragraf "... internet sitelerine erişimin engellenmesi için gerekli hukuki işlemlerin yapılmasına karar verilmiştir" diye biter (99/3'te sıra "aşağıda adresleri yer alan", 99/4'te farklı), ardından madde imli tam adres listesi gelir. [okundu: [2026/77](https://spk.gov.tr/data/6ae0e2ce8f95dc0c1408d476/2026-77.pdf), 2026/80, 2026/5]

Kripto için 99/A ve sosyal medya için 101/3 kalıpları ayrıca olabilir; güncel metinlerini bu incelemede okumadım. [doğrulanmadı]

## 2. Kullanım şartı, robots.txt, hız

- Kullanım koşulu sayfası bulunamadı. Altlıkta yalnızca "Tüm hakları saklıdır" ve kişisel veri metni var. [okundu] "Bulunamadı", "izin var" demek değil.
- <https://spk.gov.tr/robots.txt> "sayfa bulunamadı" veriyor. [okundu]
- Yazılı hız sınırı bulunamadı.
- Sunucunun `ETag` ya da `Last-Modified` gönderip göndermediği [doğrulanmadı] (yanıt başlıklarını göremedim). İlk çalıştırmada kaydedilsin.

**Öneri (benim, SPK kuralı değil):**
- Günde 1 çalıştırma, akşam değil ertesi sabah.
- Günlük: yalnızca liste sayfa 1. Haftada bir: bütün sayfalar.
- İstekler arası en az 5 saniye, tek bağlantı, yalnızca yeni ya da adresi değişmiş PDF indirilir.
- Başlık varsa `If-None-Match` / `If-Modified-Since` gönder; `304` gelirse indirme.
- `429` ya da `5xx` gelirse o günü bırak, ertesi gün dene.
- `User-Agent` proje adı olsun. İletişim adresi eklenecekse Kadircan karar verir.
- Yayında bültenin kendisi kopyalanmaz; numara, tarih ve bağlantı verilir.

## 3. Ayrıştırma riskleri

| Risk | Ne gördüm | Ne yapmalı |
|---|---|---|
| Dosya adı sapması | İki örnek, biri veri kaybettirdi | Bağlantıyı gevşek al (`.pdf`), numarayı ilk sayfadan doğrula. Numara dizisinde boşluk varsa uyar. |
| Satır sonunda bölünen adres | 2026/5'te tablo hücresinde adres tireden bölünmüş. [okundu] | Aşama 0'daki birleştirme kuralını testleriyle taşı. Şüpheliyse elle bak. |
| Engel olmayan adresler | Suç ihbarı tablosunda da adres var (2026/5). Uygulama mağazası bağlantıları engel listesinde (2026/77). | Yalnızca engel cümlesinden sonraki listeyi al. Suç ihbarı pozitif değil (mevcut karar). |
| Platform alan adının etiketlenmesi | İçe aktarıcının `PlatformDomains` listesinde uygulama mağazaları yok. | `apple.com`, `google.com` ve ortak barındırma alanları eklensin, yoksa platformun tamamı pozitif olur. |
| Alt alan adı ve yol | Listede tam adresler var | `alan_adi` sütununa kayıtlı alan adı yazılsın (mevcut karar). |
| Adres gizleme (`[.]`, `hxxp`) | Okuduğum listeler düz `https://`. Aşama 0 betiği yine de bu biçimleri tanıyor. | Normalleştirme kalsın. |
| Farklı madde imleri | 2026/5'te iki listenin imi farklı | İme göre değil adres kalıbına göre ayır. |
| OCR | Okuduğum PDF'lerde metin katmanı var. Bütün arşivde taranmış sayfa sayısı ölçülmedi. [doğrulanmadı] | OCR yazma. Sayfada metin yoksa bülteni "elle bak" diye işaretle. |
| Yanlış yazılmış adres | SPK'nın hatası veriye geçer | Düzeltme yapma, kaynağa sadık kal. |
| Geri alma ve düzeltme | İnternet sitesi engelini geri alan bir SPK bülteni bulamadım. [doğrulanmadı] | Metinde "kaldırılmasına", "iptal", "düzeltilmesine" ile "erişim" birlikte geçerse elle incele. Kayıt silinmez, not eklenir. |
| Aynı numaralı PDF'nin değişmesi | Örnek görmedim. [doğrulanmadı] | SHA-256 sakla, haftada bir son 5 bülteni karşılaştır. Fark varsa eski dosyayı da tut. |
| Kişi verisi | Bültenlerde ad-soyad ve maskeli kimlik numaraları bol | Metnin tamamı veritabanına, loga ya da hata mesajına yazılmaz. PDF yalnızca `data/private/` altında. |

Aşama 0'da tarih okuyucu 78 bültenin 76'sında başarısız olmuştu. Toplayıcı yalnızca ilk sayfadaki `2026/NN GG/AA/YYYY` satırını aramalı; bulamazsa tahmin etmemeli.

## 4. "Ne zaman biliniyordu" (known_at)

SPK yayın saatini göstermiyor. [okundu: liste yalnızca gün yazıyor] Bu yüzden tek bir sahte kesin zaman üretme. Üç ayrı alan tut:

| Alan | Anlamı |
|---|---|
| `header_date` | PDF'deki tarih. `official_actions.decision_date` budur. |
| `first_seen_at` | Toplayıcının bülteni listede ilk gördüğü an (UTC). Yayın zamanı bundan sonra olamaz. |
| `observed_at` | Kaydın veritabanına girdiği an (mevcut alan). |

- Ölçüm kodu değişmez: karar anı bülten tarihinin Türkiye saatiyle gün başıdır. Bu gerçek yayından erkendir, yani sinyale daha az veri gösterir ve erken uyarı süresini kısa gösterir. Temkinli taraf bu.
- İlk toplu indirmede `first_seen_at` yayın zamanı hakkında bilgi vermez; bu kayıtlar "geriye dönük" diye işaretlensin.
- **[çıkarım, doğrulanmadı]** PDF adresindeki 24 haneli kimliğin ilk 8 hanesi yükleme zamanına benziyor. Beş örnekte (77, 79, 80, 91, 92) bülten tarihinin akşamına ya da ertesi gece yarısından hemen sonraya denk geldi. SPK böyle bir şey belgelemiyor; `known_at` olarak kullanılmasın.

## 5. USOM

- USOM duyurusu: zararlı bağlantı listesinin `.txt` paylaşımı 1 Haziran 2026'da bitiyor, API servisleri sürüyor. [okundu: [usom.gov.tr/adres](https://www.usom.gov.tr/adres), [feeds](https://www.usom.gov.tr/feeds.html)]
- Yani resmi bir makine okur yol **duyuruluyor**. `https://www.usom.gov.tr/api/address/index` adresi `https://siberguvenlik.gov.tr/api/` adresine yönlendiriyor; orada okunabilen bir belge ya da yanıt göremedim. [doğrulanmadı]
- API adresi, biçimi, kullanım şartı, hız sınırı, yeniden yayım izni: **[doğrulanmadı]**.

Sonuç: USOM bu toplayıcıya girmesin. Şart netleşirse ayrı iş olur. Üçüncü taraf kopyaları kullanılmaz.

## 6. En küçük tasarım

**İlke:** Toplayıcı etiket yazmaz. Aday üretir, insan onaylar, mevcut içe aktarıcı yükler. Aşama 0 etiketi iki incelemeden geçmişti; otomatik yazma bu kaliteyi düşürür. İleriye dönük test için birkaç günlük gecikme sorun değildir, çünkü tarih bültenden gelir.

```
spk-collect (günde 1)  -> PDF + bulletins tablosu + aday CSV
insan incelemesi       -> onaylı CSV
mevcut CSV içe aktarma -> official_actions
```

**Girdiler:** liste adresi (ayar), yıl, izinli ana makine `spk.gov.tr`, gecikme, boyut sınırı (PDF 20 MB, HTML 2 MB), çıktı klasörü `data/private/spk/`.

**Komut adımları:**
1. Liste sayfasını al. Satır başına numara, liste tarihi, PDF adresi.
2. Hiç bağlantı çıkmazsa ya da sayfa 1'deki en büyük numara geriye giderse hata ver (sayfa yapısı değişmiş olabilir). Sessizce "yeni yok" deme.
3. Yeni numara ya da değişmiş adres için PDF indir. Yalnızca HTTPS, yönlendirme aynı ana makinede, `%PDF` kontrolü.
4. İlk sayfadan numara ve tarihi oku, liste numarasıyla karşılaştır.
5. Engel cümlelerini bul, ardındaki adresleri çıkar. Adres sayfa sonunda sürebilir.
6. Aday CSV yaz: `alan_adi,bulten_no,karar_tarihi,kategori,kaynak_url` ve inceleme için `sayfa`, `engel_maddesi`. Kategori mevcut kuralla: yalnızca kripto ya da yalnızca kaldıraçlı ise o, aksi halde `diğer`.
7. Bağlantıların bültende bölüm dışında kaldığı, cümlenin bulunup adres çıkmadığı ya da sayfada metin olmadığı durumları `inceleme_gerekli` yap.

**Yeni tablo `spk_bulletins`** (alan adı tutmaz): `number` (birincil anahtar), `header_date`, `listing_date`, `url`, `sha256`, `first_seen_at`, `fetched_at`, `etag`, `last_modified`, `status` (`no_block`, `candidates`, `needs_review`, `imported`, `failed`), `candidate_count`, `backfill` (evet/hayır).

"Engel yok" ile "okunamadı" ayrı durumlardır.

**Tekrar çalıştırma (idempotency):**
- Aynı numara, aynı adres: indirme yok.
- Aday CSV yalnızca bülten ilk işlendiğinde ya da içeriği değiştiğinde yazılır; elle düzenlenmiş dosyanın üstüne yazılmaz.
- İçe aktarıcı zaten (kaynak, bülten no, alan adı) anahtarıyla tekrar eklemiyor. SPK PDF'yi yeniden yüklerse adres değişir ve içe aktarıcı `kaynak_url` çakışması bildirir; bu beklenen uyarıdır, elle incelenir.

**Loga yazılacaklar:** bülten numarası, HTTP durum kodu, bayt, sayfa sayısı, aday sayısı, durum, hata türü. **Yazılmayacaklar:** alan adı, adres satırı, PDF metni, kişi adı, istisna mesajının içindeki ayrıştırılmış metin. SPK listesindeki adlar yayımlanabilir olsa da aynı metinde listede olmayan adresler de geçebilir.

**Metrikler:** son başarılı çalışma zamanı, son görülen bülten numarası, `needs_review` sayısı. Art arda 7 günden uzun süre başarısızsa uyarı.

**PDF kitaplığı:** .NET için PdfPig adaydır; lisansı, Türkçe metin ve satır sırası davranışı [doğrulanmadı]. Seçmeden önce Aşama 0 PDF'lerinde çalıştırıp mevcut 175 kayıtla karşılaştırın. PDF güvenilmez girdidir: sayfa ve süre sınırı koyun.

**Testler:** sentetik PDF ya da metin (`example.test`): düzensiz dosya adı, iki liste, suç ihbarı tablosu, bölünmüş adres, mağaza bağlantısı, engelsiz bülten, değişen SHA-256.

**Kabul ölçütü:** 2026/1-79 üzerinde çalışınca mevcut 175 kaydın hepsini bulmalı; 2026/5'i de almalı. Kaçan ve fazla çıkan sayıları rapora yazılmalı.

## Sınırlar

- "Erişim engeli listesinde" demek "dolandırıcı" demek değildir.
- Bölüm biçimi az sayıda bültenden görüldü (77, 80, 5 engel içeren; 90, 91, 92 içermeyen).
- Kaba alan adı sayıları doğrulanmış etiket değildir.
