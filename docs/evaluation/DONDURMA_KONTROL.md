# Kural dondurma kontrol listesi

İlk sürüm: 2026-12-31, commit `de9c11a` (git geçmişinde). Güncelleme: 2027-01-01, HEAD `ea3586a`, [DECISIONS.md](../DECISIONS.md) 2026-12-31 ve 2027-01-01 kayıtları ve kod okunarak. Hiçbir komut çalıştırılmadı, veritabanına bakılmadı.

**Sonuç: Kurallar henüz dondurulmadı ve bugün dondurulamaz.** Eşik komutu, dondurma bloğu ve kilitli test servisi artık var. 2027-01-01 kararlarının kodu yazıldı ve uydurma veriyle test edildi, gerçek veride çalıştırılmadı. İzlenen ölçüm yapılandırması yok (yalnızca [örnek dosya](../../src/Fraud.Evaluation/evaluation.example.json)). Dondurmayı ve testleri Kadircan söylemeden kimse çalıştırmaz.

## 1. Maddelerin durumu

| # | Ne gerekli | Durum (2027-01-01) |
|---|---|---|
| 1 | Dondurma kararları | Verildi ([DECISIONS.md](../DECISIONS.md), 2026-12-31 ve 2027-01-01) |
| 2 | Eşiği test sonucu basmadan hesaplayan komut | Kodda var: `eval-threshold`. Gerçek veride çalıştırılmadı |
| 3 | Dondurulan eşik ve özetler için alan, kilitli testte karşılaştırma | Kodda var: `frozen` bloğu |
| 4 | Kontrol üyelerini sınırlamak | Kodda var: `dataCutoff` (`assigned_at` alanına bakar) |
| 5 | Verinin sabitlenmesi | Kodda var: `tuningInputsSha256` ve `otherInputsSha256`. F günü veritabanı yedeğinin SHA-256'sı henüz alınmadı |
| 6 | Kilitli testin ortamı | `locked` servisi var ([docker-compose.ct.yml](../../deploy/linux/docker-compose.ct.yml)). Uydurma veriyle denendi, Ubuntu'da denenmedi |
| 7 | 2026/77 sonrası bültenler | 2026/80 ve 2026/85 onaylandı (2027-01-01). Veritabanına yüklendiği bu güncellemede doğrulanmadı |
| 8 | Sertifika, arşiv ve ortak sertifika verisi | Doğrulanmadı. Kontrol sertifikalarının yenilenmesi: kod yazıldı, toplama çalıştırılmadı |
| 9 | Taban oran | `base-rate-check` kodda var, çalıştırılmadı. Koşul bugün sağlanamıyor, 0,001 "varsayım, ölçülmedi" olarak kalacak |
| 10 | Yerli marka özeti (`signal.domesticBrandsSha256`) | Yapılandırmaya yazılmadı |
| 11 | İzlenen yapılandırma dosyası | Yok |

## 2. 2027-01-01 kararlarının durumu

| Karar | Durum |
|---|---|
| Kilitli test süresi sabit 120 gün, pencere [F, F+120] | kod yazıldı ve test edildi, 2027-01-01 |
| `baseline` toplam puandan çıkar, yalnızca kıyas | kod yazıldı ve test edildi, 2027-01-01 |
| Az alarmda ham sayı ve tek yönlü %95 üst sınır | kod yazıldı ve test edildi, 2027-01-01 |
| Geçmiş kip: 2026/77 sınırı, dondurma bloğu, izlenen yapılandırma, temiz depo, her çalıştırmanın kaydı | kod yazıldı ve test edildi, 2027-01-01 |
| Kilit kaydı veritabanında da, `docs/LOCKED_RUNS.txt` okunur | kod yazıldı ve test edildi, 2027-01-01 |
| Rapor ekrandan önce kalıcı kaydedilir, yarıda kesilen çalıştırma kuralı | kod yazıldı ve test edildi, 2027-01-01 |
| Kontrol ve pozitif sertifikaları aynı yöntemle, aynı tarihe kadar | kod yazıldı, toplama henüz çalıştırılmadı |
| Yılbaşında eski yılın son bültenleri | kod yazıldı ve test edildi, 2027-01-01 |
| Şifreli yedek (harici disk) ve geri yükleme denemesi | betikler yazıldı, geri yükleme geçici parolayla gerçek veride denendi; yedek alındı, harici diske kopyalanmadı |
| G4b'de neden yeni site olmadığı (en fazla 1 gün araştırma) | Araştırıldı, çözülmedi (2027-01-01). Sınır olarak yazılır: yeni sitelerde yanlış alarm ölçülmedi |
| 2026/80 ve 2026/85 geçmiş teste girmez | Karar verildi; aralık 2026/20-77 |

## 3. Dondurma adımları

Komutlar `dotnet run --project src/Fraud.Collectors --` ardından yazılır. Ubuntu'daki Docker komutları: [deploy/linux/README.md](../../deploy/linux/README.md).

1. Bölüm 2'deki kod işleri biter, testleri geçer, commit edilir.
2. Şifreli yedek alınır ve geri yükleme denenir.
3. `import-official-actions`, `collect-crtsh`, `collect-wayback`, `collect-shared-san`, `quality-report`.
4. `signals-brands` (yalnızca sayı ve özet basar).
5. `base-rate-check` (yalnızca sayıları ve kuralın sonucunu basar). Eşikten önce çalışır.
6. `eval-threshold` (eşik, ayar sayıları ve özetler; test sonucu basmaz).
7. Yapılandırma (`freezeDate`, `dataCutoff`, `frozen` dahil) yazılır, commit edilir ve uzak depoya itilir. **F bu commit'in tarihidir.** F günü veritabanı yedeğinin SHA-256'sı da saklanır.
8. Commit'ten hemen sonra kilitli test komutu bir kez prova edilir. Pencere dolmadığı için kilitten önce durur ve hak harcamaz.
9. Sonra: `net-describe` (yalnızca bir kez yayımlanır), F+120 günden sonra `eval-run --mode Locked --config <dosya> --commit <40 karakter>`.

İleriye dönük test için ayrıca eksikler:

- Canlı adayları dondurulmuş kuralla puanlayıp alarm listesi yazan komut yok. Var olanlar: `commit-create`, `eval-run --mode Prospective`.
- [tsa_roots.txt](../../src/Fraud.Collectors/Evaluation/tsa_roots.txt) boş. Kök, ilk alarm taahhüdünden önce commit edilmeli.
- Kontrol taahhütlerinin `.tsq` dosyaları depoda, hiçbirinin `.tsr` cevabı yok.

## 4. Özetle ya da commit ile sabitlenen girdiler

| Girdi | Nasıl sabit | Durum |
|---|---|---|
| Finans sözlüğü | [FinanceLexicon.FrozenSha256](../../src/Fraud.Domain/Signals/FinanceLexicon.cs) | hazır |
| Baseline terimleri | [BaselineTerms](../../src/Fraud.Domain/Signals/BaselineTerms.cs); commit ile | hazır |
| Yabancı marka listesi | [foreign_brands.txt](../../src/Fraud.Signals/foreign_brands.txt); commit ile | hazır. FSB listesiyle elle karşılaştırma açık ([not](../research/YABANCI_MARKA_DOGRULAMA.md)) |
| Yerli marka listesi | `signal.domesticBrandsSha256` | yazılmadı |
| Kontrol listeleri | [taahhüt dosyaları](commitments/) (G1, G2, G3 W47, G4a, G4b W47-W52) | hazır |
| Bülten aralıkları | ayar 2026/1-18, geçmiş test 2026/20-77 | karar hazır |
| Pozitifler, sertifikalar, kontrol üyeleri | iki veri özeti (`eval-threshold` basar) | kod var, değer üretilmedi |
| Küme kuralı, 10 site sınırı, sızıntı ölçütü | [PositiveClusters](../../src/Fraud.Evaluation/Clustering/PositiveClusters.cs) | hazır |

Sınır: Özet, sinyal kodunun değiştiğini göstermez, onu commit gösterir.

## 5. Kontrol grupları

**Boyutlar:** G1 66; G2 106 (hedef 300, alt sınır 100 geçildi); G3 5 (yalnızca betimleyici, W51'den itibaren bırakıldı); G4a 300; G4b W47-W52 ile 276 (hedef 700'e ulaşılmadı, ulaşılan boyut yazılır). Eşik yalnızca G4'ten seçilir. Bunlar küme boyutudur, sonuç değildir.

**Yazılı kuralların durumu** (`YÖNTEM` = [KONTROL_GRUBU_YONTEMI.md](../research/KONTROL_GRUBU_YONTEMI.md)):

| Konu | Durum |
|---|---|
| Kilitli test ve eşik, F'de dondurulmuş üyelerle | Kodda var (`dataCutoff`). F'den sonra eklenen üye yalnızca ileriye dönük teste girer |
| F'den önceki G4b üyeleri yalnızca ayar | Kodda var. Referansı [F, F+120] içinde olan üye kilitli teste girer (pencere kodda 120 gün) |
| Pozitifle bağlı kontrol ayrı tabaka | **Uygulanmayacak** (2026-12-31). Raporda "uygulanmadı" yazar; yanlış alarm oranı biraz yüksek çıkabilir |
| Günlük alarm sayısı | Verilmez, `dailyNewDomains` boş (2027-01-01) |
| 2026/5'in eklenmesi YÖNTEM değişiklik kaydında yok | DECISIONS'ta yazılı; YÖNTEM değişiklik kaydı hâlâ eksik |

## 6. Raporda yazılacak sınırlar

- Ana sonuç 48 sitelik geriye dönük testtir. Kör test değildir: siteler bültenlerden elle incelendi, adları görüldü. Oran her zaman güven aralığıyla yazılır.
- Kilitli testte çok az site beklenir. 10'dan azsa oran yerine ham sayı yazılır, süre uzatılmaz.
- Kilitli testte basit yöntemle (baseline) kıyas yapılamaz (2026-12-31). Kıyas geriye dönük testtedir.
- 276 G4b üyesinin hiçbiri seçildiğinde 28 günden yeni değil, pozitiflerin ise %23'ü karar anında yeniydi. Çözülmezse: yeni sitelerde yanlış alarm ölçülmedi.
- Zor negatifler (G3) için oran yok.
- Taban oran 0,001 varsayımdır, ölçülmedi. Yöntemde "adında anahtar kelime geçen yeni siteler" için düşünülmüştü; bu yüzden rastgele kontrol grubuyla (G4) hesaplanan precision iyimser olabilir. Bu not her precision değerinin yanında yazılır.
- Günlük alarm sayısı verilmez.
- Pozitifle bağlı kontroller ayrılmadı.
- 2026/85'teki tek kayıtta elle insan incelemesi yok. 2026/80 ve 2026/85 iki test bölmesine de girmez.
- 10 site sınırı gerçek ad sayısını her zaman görmeyebilir (DECISIONS 2026-12-26).

## 7. DNS boşluğu

Bildirilen boşluklar: 2026-11-30 - 12-24 ve 12-27. Ayrıca 2026-12-28'de bazı SERVFAIL satırlarının yerine yerel zaman aşımı yazıldı. Tarihler veritabanından doğrulanmadı.

- Karardan sonraki ağ bölümü 7 günlük ortak pencere kullanır ([NetworkIndex.AfterWindowDays](../../src/Fraud.Evaluation/Network/NetworkProfile.cs), DECISIONS 2026-11-29 ve 11-30). Penceresi olmayan birim tabana girmez.
- Karardan önceki görünümde yaş sınırı yok: Boşlukta karar verilen bir pozitif için daha eski ölçüm kullanılır. Raporda sınır olarak yazılmalı.
- Sinyaller ve eşik DNS kullanmaz. Etkilenen: `net-describe` ağ satırları ve duyarlılık satırındaki ağ kenarları.
- `net-describe` küme bölümünde küçük sayılar için açık bir bulgu var ([THREAT_MODEL.md](../THREAT_MODEL.md) 5.7, D1, kısmen kapalı). Yayımdan önce ele alınmalı.
