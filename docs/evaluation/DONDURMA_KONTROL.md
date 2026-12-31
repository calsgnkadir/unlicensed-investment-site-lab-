# Kural dondurma kontrol listesi

Tarih: 2026-12-31, commit `de9c11a`. Yalnızca kod ve belge okundu. Hiçbir komut çalıştırılmadı, veritabanına bakılmadı.

**Sonuç: Kurallar bugün dondurulamaz.** `freeze` adlı bir komut yok ([Program.cs](../../src/Fraud.Collectors/Program.cs)), seçilen eşik hiçbir yere kaydedilmiyor, izlenen bir ölçüm yapılandırması da yok (yalnızca [örnek dosya](../../src/Fraud.Evaluation/evaluation.example.json)).

## 1. Dondurmayı engelleyenler (sırayla)

| # | Ne gerekli | Nerede | Durum | Kim |
|---|---|---|---|---|
| 1 | Bölüm 7'deki kararlar | [DECISIONS.md](../DECISIONS.md) | karar bekliyor | Kadircan |
| 2 | Eşiği test sonucu basmadan hesaplayan komut | [EvaluationRunner.Run](../../src/Fraud.Evaluation/Running/EvaluationRunner.cs) | eksik | kod |
| 3 | Dondurulan eşiği yazacak alan ve kilitli testte karşılaştırma | [EvaluationConfig](../../src/Fraud.Evaluation/EvaluationConfig.cs) (bilinmeyen alanı reddeder) | eksik | kod |
| 4 | Kontrol üyelerini F ile sınırlamak | [EvaluationDataLoader](../../src/Fraud.Collectors/Evaluation/EvaluationDataLoader.cs) (`controlRows`, hafta süzgeci yok) | eksik | kod |
| 5 | Verinin sabitlenmesi (pozitifler, sertifikalar, kontrol üyeleri) için özet | kodda yok; kilit kaydı yalnızca yapılandırma, commit ve marka özetini tutar ([LockedRunGuard](../../src/Fraud.Evaluation/Running/LockedRunGuard.cs)) | eksik | kod ya da ölçüm |
| 6 | Kilitli testin çalışacağı ortam (.NET SDK, git, veritabanı) | [docker-compose.ct.yml](../../deploy/linux/docker-compose.ct.yml) `tools`: depo salt okunur, kilitli test orada çalışmaz | eksik | kod |
| 7 | 2026/77 sonrası bültenlerin incelenip yüklenmesi (kontrolle çakışma, E01) | [SPK_BULTEN_TOPLAYICI.md](../research/SPK_BULTEN_TOPLAYICI.md): 2026/80'de engel listesi var | veritabanında doğrulanamadı | ölçüm |
| 8 | Yeni pozitiflerin ve kontrollerin sertifika/arşiv verisi; ortak sertifika ad sayıları | `collect-crtsh`, `collect-wayback`, `collect-shared-san` | doğrulanamadı | ölçüm |
| 9 | Taban oranın bir kez ölçülmesi | Bölüm 5 | eksik | kod + ölçüm |
| 10 | Yerli marka özeti | `signal.domesticBrandsSha256` | eksik | ölçüm |
| 11 | İzlenen yapılandırma dosyası (sinyal, `freezeDate`, taban oran, marka özeti) | yok | eksik | ölçüm |

## 2. Dondurma adımları

Komutlar `dotnet run --project src/Fraud.Collectors --` ardından yazılır.

1. Kararlar `docs/DECISIONS.md` dosyasına yazılır.
2. Kod işleri biter (tablo 2, 3, 4, 6; taban oran komutu).
3. `import-official-actions`, `collect-crtsh`, `collect-wayback`, `collect-shared-san`, `quality-report`.
4. `signals-brands` (yalnızca sayı ve özet basar).
5. Taban oran ölçümü. **Komut yok.**
6. Eşik hesabı. **Komut yok.**
7. Yapılandırma yazılır, commit edilir ve uzak depoya itilir. **F bu commit'in tarihidir** ([yöntem 10.1, madde 2](../research/KONTROL_GRUBU_YONTEMI.md)). Verinin özeti de kaydedilir. İsteğe bağlı zaman damgası için komut yok, elle alınır.
8. Dondurmadan sonra: `net-describe --config <dosya>` (yalnızca bir kez yayımlanır), F+28 günden sonra `eval-run --mode Locked --config <dosya> --commit <40 karakter>`.

İleriye dönük test için ayrıca eksikler:
- Canlı adayları dondurulmuş kuralla puanlayıp alarm listesi yazan komut yok. Var olanlar: `commit-create`, `eval-run --mode Prospective`.
- [tsa_roots.txt](../../src/Fraud.Collectors/Evaluation/tsa_roots.txt) boş. Kök, ilk alarm taahhüdünden önce commit edilmeli.
- Kontrol taahhütlerinin `.tsq` dosyaları depoda, hiçbirinin `.tsr` cevabı yok.

## 3. Özetle sabitlenmesi gereken girdiler

| Girdi | Nasıl sabit | Durum |
|---|---|---|
| Finans sözlüğü | [FinanceLexicon.FrozenSha256](../../src/Fraud.Domain/Signals/FinanceLexicon.cs) | hazır |
| Baseline terimleri | kodda, [BaselineTerms](../../src/Fraud.Domain/Signals/BaselineTerms.cs); commit ile | hazır |
| Yabancı marka listesi | [foreign_brands.txt](../../src/Fraud.Signals/foreign_brands.txt), derlemeye gömülü; commit ile | hazır, ama FSB belgesiyle elle karşılaştırma [öneri olarak açık](../research/YABANCI_MARKA_DOGRULAMA.md) |
| Yerli marka listesi | `signal.domesticBrandsSha256` | eksik |
| Kontrol listeleri | [taahhüt dosyaları](commitments/) (G1, G2, G3 W47, G4a, G4b W47–W51) | hazır; W52 G4b taahhüdü depoda yok |
| Bülten aralıkları | `tuningBulletins` 2026/1–18, `historicalBulletins` 2026/20–77 | hazır |
| Pozitif kayıtları ve sertifikalar | özet yok | eksik |
| Sinyal parametreleri, %1 hedef, bootstrap, kontrol referansı, arşiv payı | [DECISIONS.md](../DECISIONS.md) 2026-11-16 ve 11-21 | hazır (kod ve örnek dosyadaki "onay bekliyor" notları eski) |
| Küme kuralı, 10 site sınırı, sızıntı ölçütü | [PositiveClusters](../../src/Fraud.Evaluation/Clustering/PositiveClusters.cs) | hazır |

## 4. Kontrol grupları, eşik ve çelişkiler

**Boyutlar** ([değişiklik kaydı](../research/KONTROL_GRUBU_YONTEMI.md)): G1 66; G2 106 (hedef 300, alt sınır 100 geçildi); G3 5 (yalnızca betimleyici); G4a 300 (tamam); G4b W47–W51 ile 230 (hedef 700, tamam değil). Eşik yalnızca G4'ten seçilir. Kontrolün referansı "ilk sertifika + çekilen gecikme"dir; F'den sonraya düşen kontrol eşiğe girmez. Bu yüzden G4b'nin kaçının eşiğe gireceği hesaplanmadan bilinmez.

**Eşik ne zaman hesaplanır, bakmak sayılır mı?** Kararlar yalnızca "eşik ayar verisinde seçilir" (11-16) ve "yalnızca G4" (11-21) der. Zamanı yazılı değil. Bugün eşiği görmenin tek yolu `eval-run --mode Historical`; bu komut test sonucunu da basar ve geçmiş testi bir kez çalışmalı ([ROADMAP](../ROADMAP.md) Hafta 12). Yani bugünkü yolla eşiğe bakmak, teste bakmaktır. Durum: karar bekliyor + kod eksik.

**Çelişkiler ve uygulanmamış kurallar** (`YÖNTEM` = KONTROL_GRUBU_YONTEMI.md):

| Konu | Yazılı kural | Gerçek durum |
|---|---|---|
| F'den sonraki G3/G4b üyeleri | YÖNTEM:557: kilitli test F'de dondurulmuş üyelerle çalışır | `EvaluationDataLoader.cs:62-80` bütün üyeleri yükler. Sonradan eklenen üye eşiği de değiştirebilir |
| F'den önceki G4b üyeleri | YÖNTEM:360: yalnızca ayar | `Splitter.cs:120` (`ControlPart`) ay oranıyla teste de gönderebilir (YÖNTEM 7.3 madde 2) |
| Pozitifle bağlı kontrol | YÖNTEM:473: ayrı tabaka | `EvaluationDataLoader.cs:76` bağ işaretini hep `false` verir |
| Günlük alarm için yanlış alarm | YÖNTEM:415: G3b ve G4b | DECISIONS 2026-12-25 karar 4: G3'ten oran yok |
| 2026/5 eklendi (11 alan adı) | YÖNTEM:465: ayar 123 alan adı; YÖNTEM:463: her değişiklik kayda yazılır | DECISIONS'ta yazılı, YÖNTEM değişiklik kaydında yok. Ayar döneminde ve dondurmadan önce olduğu için bölme kuralına uygun |
| G3'ün W51'den itibaren bırakılması | YÖNTEM:472: G3 1.000 | Çelişki değil: DECISIONS 2026-12-26 ve YÖNTEM:503'te kayıtlı. Bedel: zor negatif ölçümü yok |
| G4b boyutu | YÖNTEM:472: 700 | Haftada 46 ile dondurmaya kadar ulaşılamaz; raporda ulaşılan boyut yazılmalı |

## 5. Taban oran (0,001)

DECISIONS 2026-11-16: Tarafsız örneklemden bir kez ölçülür, dondurmadan önce güncellenir. **Güncelleme kaydı yok, hesaplayan komut yok.** `ct_neutral_sample` tablosunu toplayıcı yazıyor, yalnızca kontrol kurulumu okuyor. Yöntem ([YÖNTEM 8.2](../research/KONTROL_GRUBU_YONTEMI.md)) ayrıca "ilk sertifika en fazla 28 gün" süzgeci ister; bu her ad için sertifika tarihi demek. Veri miktarı doğrulanamadı. `dailyNewDomains` de boş. Taban oran eşiği değiştirmez, düzeltilmiş precision'ı değiştirir.

## 6. DNS boşluğu

Bildirilen boşluklar: 2026-11-30 – 12-24 ve 12-27. Tarihler veritabanından doğrulanmadı; DECISIONS 2026-12-25 yalnızca "3,5 hafta DNS ölçülmedi" der.

- Kodda 14 günlük ortak pencere **yok**. Karardan sonraki bölüm **7 günlük** ortak pencere kullanır ([NetworkIndex.AfterWindowDays](../../src/Fraud.Evaluation/Network/NetworkProfile.cs), DECISIONS 11-30). Pencere son DoH ölçüm gününde biter; penceresi olmayan birim tabana girmez. 12-27 gibi tek gün bunu bozmaz.
- Karardan önceki görünümde yaş sınırı yok: Boşlukta karar verilen bir pozitif için 11-29 ya da daha eski ölçüm kullanılır. Bu, raporda sınır olarak yazılmalı.
- Sinyaller ve eşik DNS kullanmaz. Etkilenen: `net-describe` ağ satırları ve duyarlılık satırındaki ağ kenarları.
- `net-describe` küme bölümünde küçük sayılar için açık bir bulgu var ([THREAT_MODEL.md](../THREAT_MODEL.md) 5.7, D1). Yayımdan önce ele alınmalı.

## 7. Kadircan'ın kararları

**Güncelleme, 2026-12-31:** İlk iki soru, G4b boyutu ve taban oran soruları önerildiği gibi kararlaştırıldı ([DECISIONS.md](../DECISIONS.md), 2026-12-31). Üye sınırı, G4b'nin ayar tarafında kalması ve bağlı kontrol zaten yazılı kurallardır, kodlanacak. Veri özeti ve yabancı marka karşılaştırması açık.

| Soru | Öneri |
|---|---|
| Kilitli testte hangi tek sinyal çalışacak? | `sum`: baseline, brand, new-cert-lexicon, cert-burst. Test sonucuna bakmadan seçilsin. Kilitli testte baseline ayrıca ölçülemez; bu yazılsın |
| Eşik, yalnızca ayar verisinden, dondurmadan önce hesaplansın mı? | Evet; yalnızca eşik ve sayılar basılsın, önce karar kaydedilsin |
| F'den sonra eklenen kontrol üyeleri dışarıda mı kalsın? | Evet, yazılı kural bu (YÖNTEM:557) |
| F'den önceki G4b üyeleri ay oranıyla mı bölünsün, yalnız ayar mı? | Yalnız ayar (YÖNTEM:360); eşik kümesi büyür |
| Pozitifle bağlı kontrol kuralı kodlansın mı? | Kodlansın; yetişmezse uygulanmadığı kayda yazılsın |
| G4b 700'e ulaşmadan dondurulsun mu? | Evet; ulaşılan boyut yazılsın. W52 dahil edilecekse F'den önce kurulsun |
| Taban oran ölçülemezse 0,001 kalsın mı? | Ölçüm denensin; olmazsa 0,001 "varsayım" diye kalsın, kural değişikliği kaydedilsin |
| Veri hangi özetle sabitlensin? | F günü veritabanı yedeği alınsın, SHA-256'sı commit edilsin |
| Yabancı marka listesi FSB belgesiyle bir kez karşılaştırılsın mı? | Evet, dondurmadan önce |
