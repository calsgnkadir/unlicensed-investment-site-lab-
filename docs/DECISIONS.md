# Kararlar

Her kayıt: tarih, karar, neden, alternatif.

## 2026-11-12: Etiket verisi (Aşama 0)

**Karar:** Pozitif etiketler, 2026 SPK bültenlerindeki erişim engeli listelerinden şu adımlarla çıkarıldı:

1. `scripts/phase0/extract_candidates.py`, 78 bültenden aday adresleri çıkardı. Sayfa altlığındaki adres ifadesi ve SPK'nın kendi adresi elendi, böylece 24 bültenden 201 alan adı ve bülten çifti kaldı.
2. Her çift, iki bağımsız ve yazılım destekli incelemeyle bültenin kendi metninden kontrol edildi. İki inceleme birbirinin sonucunu görmedi. Karar, tarih ve kategori 201 satırın tamamında aynı çıktı.
3. Üçüncü kontrol, basit bir bölüm başlığı kuralıyla yapıldı. Kuralın uyuşmadığı 27 satırın hepsi elle açıklandı: Satır sonunda bölünmüş başlık, uygulama mağazası bağlantısı ve kısaltma servisi.
4. Sonuç olarak 21 bültenden 175 kayıt ve 171 farklı alan adı elde edildi. Bu kayıtlar `data/private/phase0/engellenenler.csv` dosyasında tutulur ve git dışındadır.

**Neden:** Etiket, ölçümün temeli. Tek bir geçişte yapılan hata bütün sonuçlara taşınır.

**Alternatif:** Tamamen elle doğrulama. Daha yavaş olurdu, ama kontrol bir kişiye bağlı olurdu.

**Elle örnek kontrolü (2026-11-15):** `scripts/phase0/make_manual_check.py` 175 kayıttan 10 tanesini sabit tohumla (`elle-kontrol-2026-11-15`) rastgele seçti. Seçilen kayıtlar 6 farklı bültenden geliyor. Kadircan her kaydı bültenin PDF'inde açtı ve dört soruya baktı: Adres bültende geçiyor mu, erişim engeli listesinde mi, karar tarihi doğru mu, kategori doğru mu? 10 kaydın 10'unda dört soruya da "doğru" sonucunu bildirdi. Sonuç tek tek hücrelere değil, toplu olarak bildirildi. 10 kayıtlık bir örnek büyük hataları yakalar ama küçük bir hata oranını dışlamaz: 0/10 hata için %95 üst sınır yaklaşık %26'dır.

**Sınır:** İncelemeler bülten metnine dayanır. Bültende yanlış yazılmış bir adres, veride de yanlış kalır.

### Ayrıntı kuralları

| Durum | Karar | Sayı |
|---|---|---|
| Adres suç duyurusu veya suç ihbarı tablosunda | Pozitif değil. Ayrı bir karar türü | 18 |
| Mevzuat ifadesinin alan adı sanılması | Pozitif değil | 3 |
| Uygulama mağazasında tek uygulama sayfası | Pozitif değil. Mağazanın alan adı engelli değil | 2 |
| Kısaltma servisinde tek bir yol | Belirsiz, veriye alınmadı | 1 |
| Listede yalnızca alt alan adı veya yol geçiyor | Kayıtlı alan adı pozitif sayıldı, gerekçe notu tutuldu | 74 |
| Ortak barındırma alanındaki tek bir alt alan adı | Veriye alınmadı. Kök alan adı başka siteleri de barındırıyor olabilir | 2 |
| Aynı alan adı farklı bültenlerde farklı bölümlerde | Karar bülten bazında verildi | |

- **Karar tarihi:** Bültenin ilk sayfasındaki tarih. Kurul toplantı tarihi kullanılmadı.
- **Kategori:** Liste girişi yalnızca kripto veya yalnızca kaldıraçlı işlem diyorsa o kategori. İkisini birlikte sayıyorsa ya da tür yazmıyorsa (99/3 listeleri) `diğer`. Bu tutucu bir seçim ve `diğer` sayısını artırır.
- **Kişi adına benzeyen alan adları:** Listede açıkça geçtikleri için veride kalırlar, ama panelde ve raporda adlarıyla gösterilmezler.
- **Etiketin anlamı:** "SPK erişim engeli listesinde" demektir, "dolandırıcı" demek değildir.

## 2026-11-13: DNS ölçüm konumu ve DNS kodu (Hafta 4)

**Karar:** DNS ölçümü Ubuntu makinesinden yapılır (ölçüm konumu `tr-ev-ubuntu`). Her alan adı aynı çözücüye üç yoldan sorulur: Düz UDP, TCP ve şifreli DoH (RFC 8484). Sonuçları birbirinden farklı çıkan sorgular "araya girme şüphesi" olarak işaretlenir. Cevapta bilinen bir engel sayfası IP'si varsa sorgu "engel işareti" alır ve barındırma bilgisi sayılmaz. Bütün gruplar (SPK listesi, adaylar, kontrol grubu) aynı konumdan ve aynı çözücülerden ölçülür.

**DNS paket kodu:** DNS paketini kuran ve çözen kodu (RFC 1035) proje içinde yazıyoruz, hazır kütüphane kullanmıyoruz. Kodun açıklamasını Kadircan satır satır okuyup anlayacak.

**Neden:** Türkiye'de erişim engelleri DNS cevabı değiştirilerek uygulanabiliyor. Güncel OONI bulguları büyük platformlar için bunu gösteriyor. Açık çözücülere giden UDP 53 trafiğinin bugün yakalanıp yakalanmadığına dair 2024–2026 tarihli bir ölçüm bulunamadı (bkz. [research/HAFTA4_AG_KAYNAKLARI.md](research/HAFTA4_AG_KAYNAKLARI.md)). Ev bağlantısından yapılan ölçüm bu yüzden kendiliğinden geçerli sayılmaz, karşılaştırmayla doğrulanır. DoH, servis sağlayıcının cevabı değiştirmesine karşı korur.

**Alternatif:** Yurt dışında bir sanal sunucu. Engelden etkilenmez, ama aylık ücreti var ve yönetilmesi gereken ikinci bir makine demek. Karşılaştırma araya girmenin yaygın olduğunu gösterirse bu seçenek yeniden ele alınır.

**Sınır:**
- Ölçüm tek konumdan ve tek servis sağlayıcıdan yapılıyor.
- Kullanılan herkese açık çözücüler sorgulanan alan adlarını görür.
- Sonuç, "bu servis sağlayıcıdan, bu zamanda görünen cevap" olarak yazılır.
- Geçmiş tarihlerin DNS verisine erişimimiz yok. Ölçüm ancak bugünden itibaren yapılabiliyor.

## 2026-11-13: Ağ verisinin saklanması

**Karar:** DNS, RIPEstat ve InternetDB kayıtları yerel PostgreSQL veritabanında tutulur. Veritabanı ve `pg_dump` yedekleri `data/private/` ile aynı gizlilik düzeyindedir: Repoya girmez, paylaşılmaz, rapora yalnızca toplu sayı olarak çıkar. InternetDB'nin `vulns` ve `hostnames` alanları saklanmaz.

**Neden:** Kural 8 şüpheli listenin ve port verisinin repoya girmemesini ister. Veritabanı da repo dışında, bu yüzden aynı korumayı sağlıyor. Veriyi ayrıca dosyaya yazmak, sızabilecek ikinci bir kopya yaratırdı.

## 2026-11-15: Sinyal ve ölçüm kodunu kim yazar

**Karar:** Hafta 6'dan itibaren `Fraud.Signals`, `Fraud.Evaluation` ve `Fraud.Claims` kodunu Kadircan yazmaz. Bu kod, yapay zekâ destekli olarak geliştirilir. Kadircan'ın kendi ifadesi: "hafta 6 dan itibaren kodları ben yazamayacağım bu senin için ben çalışıp öğrenirim sen başla".

**Şart:** Her modülle birlikte `docs/learn/` altında satır satır bir okuma rehberi ve sınama soruları yazılır. Kadircan, kodun her satırını mülakatta açıklayabilecek düzeye gelene kadar bu rehberle çalışır. Ölçüm kuralları değişmez:
- Geleceğe ait veri kullanılmaz.
- Ayar ve test verisi ayrılır.
- Kilitli test bir kez çalışır.
- Sonuca göre kural değiştirilmez.

**Neden:** Projenin takvimi ile Kadircan'ın ders ve staj başvuru yükü bir arada yürütülmüyor. Öğrenme hedefi kodu yazmaktan, kodu anlayıp savunabilmeye kaydırıldı.

**Alternatif:** Kodun tamamını Kadircan'ın yazması (önceki kural). Daha fazla öğrenme sağlar, ama zaman planına sığmıyor.

**Sınır:** Kod Kadircan'ın elinden çıkmadığı için mülakatta "yapay zekâ destekli geliştirildi, her satırını anlıyor ve savunabiliyorum" şeklinde anlatılmalıdır.

## 2026-11-16: Ölçüm varsayılanları (Hafta 6)

Bu kararlar Kadircan tarafından onaylandı. Hiçbir sinyal sonucu görülmeden alındı.

| Konu | Karar |
|---|---|
| Alarm eşiği | Ayar bölümündeki G3 ve G4 kontrollerinde en fazla %1 yanlış alarm. Eşik yalnızca ayar verisinde seçilir. |
| Taban oran (π) | 0,001. Bu bir varsayımdır, ölçülmüş değer değildir. Tarafsız örneklem birikince gerçek oran ölçülür ve kurallar dondurulmadan önce bir kez güncellenir. Bu güncelleme de buraya yazılır. |
| Kilitli testteki kontroller | Bir kontrol, referans zamanı [F, F+28] penceresine düşüyorsa teste girer. Pozitiflerle aynı kural kullanılır. Bu, KONTROL_GRUBU_YONTEMI.md 7.3 madde 4'teki "ilk görülme" kuralından bilinçli bir sapmadır. |
| Küçük sayılar | 5'ten küçük hücreler "<5" olarak yazılır. 10'dan küçük tabakalarda yüzde verilmez, yalnızca ham sayı verilir. Erken uyarı ve örneklem içi precision için de aynı kural geçerlidir. |

**Teknik varsayılanlar:** Aşağıdaki değerler yapılandırmadan değiştirilebilir. Değiştirilirse bu bölüme yazılır.

| Konu | Varsayılan |
|---|---|
| Bootstrap | 2000 tekrar. Yeniden örnekleme küme ve bülten düzeyinde yapılır. |
| Kontrolün referans zamanı | Eşleşmiş gecikme: kontrolün ilk sertifikasına, ayar pozitiflerinin "ilk sertifika → karar" dağılımından tohumlu olarak çekilen bir gecikme eklenir. |
| Arşiv kaydının bilinir sayıldığı an | Kayıt zamanı + 7 gün. İleriye dönük testte bizim kaydı gördüğümüz an. |
| Sertifikanın bilinir sayıldığı an | Geçmiş testinde not_before. Bu bir varsayımdır. İleriye dönük testte bizim sertifikayı gördüğümüz an. |
| DNS, RIPEstat ve InternetDB | Sorgu zamanı. Geçmiş veri testinde kullanılmaz. |
| Karar anı | Bültenin tarihi, Türkiye saatiyle gün başı. |

## 2026-11-16: Denetim sonrası ölçüm kuralı düzeltmeleri (Hafta 6)

Ölçüm kodunu iki bağımsız denetim inceledi: kodun öğretilmesi sırasında yapılan bir okuma ve bir güvenlik denetimi. Aşağıdaki kurallar bu denetimlerde bulunan sorunlar yüzünden değişti. Hiçbir sinyal sonucu görülmeden, kurallar dondurulmadan önce değiştiler.

1. **Gün ızgarası:** Bütün görünüm anları ve referans zamanları Türkiye saatiyle gün başına hizalanır. Önceki halde pozitifler hep gece yarısından bir an önce değerlendiriliyordu, kontroller ise günün rastgele bir saatinde. Yalnızca saate bakan sahte bir sinyal iki grubu kusursuz ayırdı.
2. **Günlük değerlendirme:** Sinyal, ilk gözlemden referanstan önceki son güne kadar her gün değerlendirilir. İlk alarm gün düzeyinde kaydedilir.
3. **İleriye dönük test:**
   - Alarm kümesi taahhüt edilmiş listeden okunur. Sonradan yeniden hesaplanmaz.
   - Test kümesi, referans zamanı taahhüt anından sonra olan ve ayar verisiyle bağlantısı olmayan birimlerden oluşur.
   - Bu testte sertifika, ancak bizim onu gördüğümüz andan itibaren bilinir sayılır.
4. **Geleceğe düşen kontroller:** Referans zamanı "şimdi"den sonraya düşen kontrol dışarıda kalır. F'den sonraya düşen kontrol yalnızca kilitli pencereye girebilir. Dışarıda kalanların sayısı rapora yazılır.
5. **Sertifikası bilinmeyen pozitif:** İlk sertifikası bilinmeyen pozitif ölçümden çıkarılır. Önceden "eski" sayılıyordu. Kontrol tarafında aynı kural zaten uygulanıyordu. İki sayı da raporlanır.
6. **Yaşı bilinmeyen alt grup:** İlk sertifikası karardan sonra olan pozitif "yeni" sayılmaz, "yaşı bilinmiyor" alt grubuna girer.
7. **Ayara bağlı birimler:** Ayar verisindeki bir birimle aynı bülten ya da küme bileşenine giren hiçbir birim ileriye dönük teste girmez.
8. **Küçük sayılar:** Ham sayı kuralı erken uyarıya ve örneklem içi precision'a da uygulanır. 5'ten küçük her hücre "<5" yazılır.
9. **Taahhüt kayıtları:** Kayıtlar, taahhüt edilmeden önce kayıtlı alan adı biçimine çevrilir: küçük harf, punycode, alt alan adı atılmış.
10. **Kilitli test şartları:** Kilitli test ancak şu durumda çalışır: Çalışma ağacı temiz, verilen commit HEAD ile aynı ve yapılandırma dosyası git'te izleniyor. Yapılandırma hatası kilidi harcamaz. Kilit dosyasının yeri yapılandırmayla değiştirilemez.
11. **Kapsama uyarısı:** Bir kontrol grubunda sertifika, arşiv ya da DNS kaydı olanların payı pozitiflerden 0,20'den fazla farklıysa rapor en üstte uyarı verir. Bu durumda "veri var mı" bilgisi tek başına etiketi ele verebilir.

**Ek düzeltmeler (2026-11-16, ikinci denetim turu, sonuç görülmeden):**

12. **İleriye dönük test zamanı:** Taahhüdün zamanı artık dosyadaki beyandan alınmıyor. Bağımsız bir zaman damgası servisinin imzalı RFC 3161 cevabındaki `genTime` kullanılıyor. Cevap doğrulanamazsa sonuç basılmaz. Zaman damgası servisinin kök sertifikası yapılandırmada zorunludur.
13. **İleriye dönük testte sertifika şartı:** İlk sertifikası bilinmeyen birim, pozitif ya da kontrol fark etmeksizin dışarıda kalır.
14. **Küçük hücreler:** Bir hücredeki isabet sayısı ya da tümleyeni 5'ten küçükse yalnızca aralık yazılır. Oran, güven aralığı ve o sayıdan geri hesaplanabilecek her değer (precision, düzeltilmiş precision, günlük alarm) gizlenir.
15. **Kapsama uyarısı:** Yalnızca referans zamanından önce bilinen kayıtları sayar. Böylece sinyalin gerçekten görebildiği veri ölçülür.
16. **Kilitli test:** Kilit dosyası git klasöründe tutulur. Aynı depodan açılan bütün çalışma kopyaları aynı kilidi paylaşır. Çalışan programın derlendiği commit HEAD ile aynı olmalıdır. Kilitli test çalışınca komut, kilit kaydının özetini commit etmek ve zaman damgası almak için gereken adımları yazdırır. Bu adımlar elle yapılır ve zorunludur. Depo başka bir yere kopyalanırsa yerel kilit işe yaramaz. Kopyalamaya karşı tek koruma bu dış kayıttır.

**Ek düzeltmeler (2026-11-20, üçüncü denetim turu, sonuç görülmeden):**

17. **Kilitli test temiz kopyada çalışır.** Kilitli test yalnızca HEAD'den açılmış, temiz ve geçici bir git worktree'de derlenen programla çalışır. `src/` ya da `tests/` altında git'in yok saydığı bir dosya varsa çalıştırma reddedilir. Programın derlendiği commit HEAD ile aynı olmak zorundadır. Bilinen sınır: Aynı makinede elle açılmış bir worktree bu otomatik açılandan ayırt edilemez. Tam kanıt için programın CI'da derlenmesi gerekir.
18. **İleriye dönük test yalnızca sabitlenmiş TSA köklerini kabul eder.** Kabul edilen kökler `src/Fraud.Collectors/Evaluation/tsa_roots.txt` dosyasında tutulur. Liste boşken ileriye dönük test çalışmaz. Bir kök, taahhütten önce bu listeye eklenip commit edilmelidir. Zaman damgasının iptal edilip edilmediği (CRL/OCSP) denetlenmez.
19. **Eski konumdaki kilit yeni konuma taşınır.** Kilit kaydı eski konumda bulunursa yeni konuma taşınır. O kayıt varken alınan her yeni bilet "yeniden çalıştırma" sayılır.
20. **İleriye dönük test de temiz kopyada çalışır.** İleriye dönük test de yalnızca HEAD'den açılmış temiz ve geçici bir worktree'de derlenen programla çalışır. `--commit` zorunludur. Kullanılan TSA kökünün `tsa_roots.txt` dosyasına eklendiği commit, damga zamanından önce olmalıdır. Değilse ya da böyle bir commit bulunamazsa sonuç basılmaz. Bilinen sınır: Commit tarihi, commit'i yapanın kendi beyanıdır. Kasıtlı geriye tarihlemeye karşı tek koruma, kökü ekleyen commit'in taahhütten önce uzak depoya itilmesi ya da damgalanmasıdır.

## 2026-11-20: Kontrol grubu kurulumunda verilen kararlar

| Konu | Karar |
|---|---|
| Tek grup kuralı | Bir alan adı yalnızca bir kontrol grubunda bulunabilir. Gruplar sırayla kurulur. Daha önce başka bir gruba girmiş bir ad sonraki gruba alınmaz ve E02 koduyla elenir. Bu, KONTROL_GRUBU_YONTEMI.md 4.2 madde 6'dan bilinçli bir sapmadır. Belgeye göre sonradan G3'e giren bir ad G4a'dan çıkarılmıyordu. Seçilen yol, sonuçların daha sade okunmasını sağlar. |
| K çerçevesi | G3'ün K çerçevesine de N çerçevesindeki kurallar uygulanır: donmuş sözlük, "yeni" şartı (ilk sertifika en fazla 28 gün önce) ve çerçeve başına haftada en fazla 60 ad. Bir adın ilk görülme zamanı, `ct_candidates` tablosundaki en eski kayıt zamanıdır. |
| Kişi adı deseni (E04) | Belge yalnızca sayım yapılmasını istiyor ve desen tanımlamıyor. Bu yüzden şimdilik uygulanmadı. Desen tanımlanırsa uygulanması buraya yazılır. |
| Kontrol komutlarının çalıştığı yer | Kontrol komutları Ubuntu'da Docker Compose'un `tools` profilindeki servisle çalışır. Servis .NET SDK imajını kullanır ve veritabanına iç ağ üzerinden bağlanır. Veritabanı portu dışarı açılmaz. |

## 2026-11-21: Hafta 7 sinyal kuralları

Aşağıdaki kurallar gerçek veri görülmeden, kod yazılırken belirlendi. Eşiklerin hiçbiri ayar verisinde ya da sonuca bakılarak seçilmedi.

| Konu | Karar |
|---|---|
| Baseline | Alan adının en soldaki etiketinde, aday süzgecindeki 8 terimden biri geçiyor mu? Terimler tek bir kaynaktan okunur. K çerçevesinde baseline tanım gereği alarm verir, bu yüzden sonuçlar çerçeve başına ayrı raporlanır. |
| Yeni sertifika + sözlük | Alan adının ilk sertifikası, görünüm anından en fazla 28 gün önce alınmış olmalı. Ayrıca alan adı geniş finans sözlüğüyle eşleşmeli. 28 gün, kilitli test penceresiyle aynı uzunlukta. Bilinen sınır: Geçmiş veri testinde bu sinyal pratikte "sözlük eşleşmesi + en az bir sertifika" anlamına gelir. |
| Sertifika patlaması | Görünüm anından önceki 30 günde en az 5 farklı sertifika. Gerekçe: Let's Encrypt sertifikası 90 gün geçerlidir ve 60. günde yenilenir. Normal bir alan adı 30 günde 1–2 sertifika alır. |
| Numaralı ad | Etiket bir rakamla bitiyorsa ya da etikette art arda iki rakam varsa. |
| Marka benzerliği | Yerli liste G1'deki BDDK bankalarının adlarından türetilir. Bu liste özeldir ve `data/private` altında tutulur. Yabancı liste FSB'nin G-SIB listesinden alınır ve donmuş bir dosyada durur. Bu listenin resmi kaynakla doğrulanması sürüyor. 5 karakterden kısa markalar listeye alınmaz. Eşleşme kuralı: Görsel olarak benzer karakterler dönüştürülür; sonra etiket markayı içeriyorsa ya da Levenshtein uzaklığı küçükse eşleşme sayılır. Uzaklık sınırı 8 karakterden kısa markalarda 1, daha uzun markalarda 2'dir. Markanın kendisi alarm vermez. |
| Birleşik skor | Sinyallerin ağırlıksız toplamı kullanılır, mantıksal VEYA kullanılmaz. Gerekçe: Eşik, ayar kontrollerinde en fazla %1 yanlış alarm verecek şekilde seçiliyor. VEYA kullanılsaydı, kontrollerin %1'inden fazlasında 1 veren tek bir parça yüzünden birleşik sinyal hiç alarm veremezdi. Toplam kullanıldığında eşik 1 seçilirse sonuç VEYA ile aynıdır. |
| Ablasyon | Her sinyal için "TOPLAM − x" ile karşılaştırma yapılır. ML.NET modeli ancak baseline'ı geçen bir sinyal görülürse denenir. |

## 2026-11-21: Eşik seçimi yalnızca tarafsız kontrollerden yapılır (sonuç görülmeden)

**Sorun:** Kod okunurken şu fark edildi: Eşik, G3 ve G4'teki ayar kontrollerinden seçiliyordu. G3 finans sözlüğüyle, K çerçevesi de aday kelime süzgeciyle seçildiği için bu birimler bazı sinyallerde tanım gereği 1 puan alır. Bu birimler eşik seçimine girerse, eşik %1 yanlış alarm sınırını tutturmak için 1'in üstüne çıkar ve o sinyal hiç alarm vermez. Örneğin baseline ölçüm yapılmadan susturulmuş olur. Ayrıca eşik, bizim belirlediğimiz G3:G4 ve K:N oranlarına bağımlı hale gelir.

**Karar:** Eşik yalnızca G4'ün (G4a ve G4b) ayar bölümündeki kontrollerden seçilir. G4, alan adındaki kelimeye bakılmadan rastgele seçilir. G1, G2 ve G3 eşik seçimine girmez. Bu gruplar, seçilen eşikte ne kadar yanlış alarm ürettiklerini göstermek için grup ve çerçeve başına ayrı raporlanır.

**Ek düzeltmeler:**
- **Patlama sinyali:** Bir sertifika, yayıncı ve seri numarası çiftine göre bir kez sayılır. Böylece aynı sertifikanın ön sertifikası (precertificate) ve son hali iki sertifika sayılmaz.
- **Ablasyon raporu:** Her satır kendi eşiğini seçtiği için "TOPLAM − x" farkı, eşiğin değişmesinden gelen etkiyi de içerir. Rapor bunu açıkça yazar. Ayrıca her satır için TOPLAM'ın eşiği sabit tutularak hesaplanan farkı da gösterir.

## 2026-11-24: Eşik kümesi ve ablasyon raporunda dört küçük dürüstlük düzeltmesi

Bu düzeltmeler kod okunurken bulundu. Hiçbiri bir sonuca bakılarak yapılmadı. Kilitli test ve taahhüt kodu değişmedi. Bugünkü veride ilk ikisi sonucu değiştirmez, çünkü G4'te K çerçevesinden gelen ya da tanınmayan gruptan bir birim yok. Bu iki düzeltme ileride yapılabilecek bir hatanın sessizce ölçüme karışmasını engeller.

1. **K çerçevesi eşik kümesine girmez.** Eşik kümesi önceden yalnızca gruba bakıyordu ("G4 mü?"). G4b bugün yalnızca N çerçevesinden kuruluyor. Ama ileride K çerçevesinden bir G4 birimi gelirse, bu birim eşik kümesine sessizce girerdi. K birimleri kelime süzgecinden geçtiği için eşiği yukarı iter. Artık süzgeç K çerçevesini de açıkça dışarıda bırakıyor. Baseline açıklamasındaki "G4b'nin K kısmı" ifadesi de yanlıştı. G4b yalnızca N çerçevesinden kurulduğu için bu ifade düzeltildi.
2. **Tanınmayan kontrol grubu hata verir.** Kontrol grubunu ölçüm grubuna çeviren kod, tanımadığı her grubu G4 sayıyordu. Bu durumda eklenecek yeni bir grup kendiliğinden eşik kümesine girerdi. Artık G4a ve G4b açıkça yazılıyor. Tanınmayan bir grup olursa çalıştırma durur. Hata mesajında yalnızca grubun sayısal değeri yazar, alan adı yazmaz.
3. **Rapor eşik kümesinin nereden geldiğini yazar.** Rapor önceden eşik kümesinin yalnızca toplam sayısını ("n=") veriyordu. Artık ayar bölümündeki G4a ve G4b sayıları ayrı ayrı yazılır. Küçük hücre kuralı uygulanır: 5'ten küçük bir sayı "<5" diye yazılır. Böyle bir durumda öteki sayı da "-" olarak gizlenir, çünkü toplam basılı olduğundan çıkarma yapılarak gizli sayı bulunabilirdi.
4. **Ablasyonda anlamsız fark basılmaz.** Tek bir parçanın puanı yalnızca 0 ya da 1 olabilir. TOPLAM'ın eşiği 1'in üstündeyse tek parça bu eşiğe hiçbir zaman ulaşamaz. Bu yüzden "TOPLAM eşiğiyle" farkı her seferinde TOPLAM recall'un eksi değeri çıkar ve sinyal hakkında bilgi vermez. Bu durumda tek parçalı satırlarda artık sayı yerine "uygulanmaz" ve kısa bir gerekçe yazılır. Bu kural yalnızca eşiğe bakar, sonuca bakmaz. "TOPLAM − x" satırlarında sabit eşikli fark eskisi gibi hesaplanır, çünkü orada sorulan soru tam olarak budur: Sinyal çıkarılırsa aynı eşikte ne kaybedilir?

## 2026-11-24: G2 kuralları raporda uygulanır, ablasyonda tek parça kuralı düzeltildi

Bu iki eksik kod okunurken bulundu. Hiçbiri bir sonuca bakılarak yapılmadı. Kilitli test, taahhüt, bölme ve eşik seçme kodu değişmedi. G2 eşik kümesine eskisi gibi girmez.

1. **G2 "yeterli örnek yok" kuralı artık raporda uygulanıyor.** 2026-11-21 kaydında şu kural yazılıydı: G2 kurulumunda 100'den az ad kalırsa grup "yeterli örnek yok" diye raporlanır ve oran verilmez. Kurulum komutu bu durumda yalnızca bir uyarı basıyor ve manifest dosyasına bir işaret yazıyordu. Değerlendirme raporu bu işareti hiç okumuyordu. Artık rapor, veritabanındaki G2 kurulum kaydına (seçilen üye sayısı) bakıyor. Bu sayı 100'den azsa G2 satırında yalnızca "yeterli örnek yok" ve birim sayısı yazıyor. Oran, aralık, isabet sayısı ve precision yazılmıyor. Manifest yerine veritabanı seçildi, çünkü kurulum kaydı üyelerle aynı işlemde yazılıyor ve ikisi her zaman birbirini tutuyor. Manifest ise bu işlemden sonra ayrı bir dosyaya yazılıyor, eksik kalabilir ya da elle değişebilir. G2 üyesi olduğu halde kurulum kaydı yoksa rapor yine oran vermiyor, çünkü kuralın geçtiği gösterilemiyor.
2. **G2 sonucu Türkiye'ye bağlı alt küme için de yazılıyor.** 2026-11-21 kaydında Türkiye bağı bir etiket olarak tanımlandı ve sonuçların hem tamamı hem bu alt küme için yazılacağı söylendi. Etiket veritabanında vardı ama ölçüme taşınmıyordu. Artık her G2 biriminde bu etiket var ve rapor G2 satırının hemen altına "Türkiye bağlantılı alt küme" satırını ekliyor. Küçük hücre kuralı burada da geçerli: Alt küme ya da tümleyeni (tamamı eksi alt küme) küçükse, alt küme satırında hiçbir sonuç sayısı yazılmıyor. Tamamı zaten basılı olduğu için, çıkarma yapılarak tümleyenin küçük sayısı bulunabilirdi. Alt küme satırında precision ve günlük alarm gibi türetilmiş değerler hiç yazılmıyor.
3. **Ablasyonda tek parça kuralı artık parça sayısına bakıyor.** Bir önceki kayıtta (madde 4) tek parçalı satırlarda "TOPLAM eşiğiyle" farkının basılmaması kararlaştırılmıştı. Ama "tek parça" bilgisi yalnızca tek sinyal satırlarına veriliyordu. Yalnızca iki parça varsa, "TOPLAM − x" satırında da tek parça kalır ve aynı sorun oluşur: Fark her seferinde TOPLAM recall'un eksi değeri çıkar. Artık her satırın kaç parçadan oluştuğu sayılıyor. Tek parça kalan her satırda, TOPLAM eşiği 1'in üstündeyse sayı yerine "uygulanmaz" yazılıyor. Bu kural yalnızca satırın yapısına ve eşiğe bakar, sonuca bakmaz. Bu nedenle önceki kaydın "TOPLAM − x satırlarında fark eskisi gibi hesaplanır" cümlesi artık yalnızca birden çok parça kalan satırlar için geçerli.
4. **Kural genişletildi (Kadircan onayladı, hiçbir sonuç görülmeden).** Madde 3'teki kural yalnızca tek parçayı kapsıyordu. Her parça 0 ya da 1 puan verdiği için k parçalı bir satır en çok k puan alır. Artık satırın parça sayısı TOPLAM eşiğinden küçükse (örneğin eşik "en az 3 parça" iken 2 parçalı "TOPLAM − x" satırı) sabit eşikli sürüm çalıştırılmıyor, yerine "uygulanmaz" ve gerekçe yazılıyor. Eşik tam olarak parça sayısına eşitse satır eşiğe ulaşabildiği için normal hesaplanıyor.

## 2026-11-24: Hafta 8 ağ betimlemesi ve basit küme analizi

Bu kurallar kod yazılırken, gerçek veriyle hiç çalıştırılmadan belirlendi. Hiçbir sayı sonuca bakılarak seçilmedi. Kilitli test, taahhüt, eşik seçme ve bölme kodu değişmedi.

**Komut:** `net-describe --config <dosya>`. Ağa istek atmaz, yalnızca veritabanındaki DNS, RIPEstat ve InternetDB satırlarını okur. Yapılandırma `eval-run` ile aynı dosyadır. Böylece kontrollerin referans zamanı ve bootstrap tohumu ölçümdekiyle aynı kuralla hesaplanır. Çıktıda alan adı, IP ve NS adı yoktur.

| Konu | Karar |
|---|---|
| Görünüm anı | Sinyallerle aynı kural: Her birim, referans gününden önceki son TR gününün sonuna kadar sorgulanmış kaydı görür. DNS, RIPEstat ve InternetDB kaydı sorgu anında bilinir sayılır. Pozitifin referansı SPK karar günüdür. |
| Hangi DNS kaydı | Yalnızca DoH cevabı. RIPEstat ve InternetDB'ye giden IP'ler de yalnızca DoH'tan alınıyor, kural aynı kalsın. Görünüm anından önceki son ölçüm günü kullanılır. Eski günlerin IP'leri eklenmez, çünkü artık geçerli olmayabilirler. |
| DNS sonucu | Aynı gün iki çözücü farklı cevap verirse şu sıra uygulanır: adres dönüyor, engel işareti, NXDOMAIN, boş cevap, SERVFAIL, öteki hata. Gerçek bir cevap hatadan önce gelir. Hata hiçbir zaman "kayıt yok" sayılmaz. |
| Taban | Her oranın paydası aynıdır: DNS kaydı bilinen birimler. İç içe paydalar her alt satırda üst satırın sayısını açık ederdi. Tümleyen küçük olunca da (ör. 41 bankanın 40'ı çözülüyor) bütün alt satırların gizlenmesi gerekirdi. Yalnızca port satırları iç içedir. Orada üst satır küçük hücreyse alt satır yazılmaz. |
| Küçük hücre | Ölçüm raporundaki kural geçerli: 5'ten küçük sayı ya da tümleyeni yazılmaz, 10'dan az birimde oran verilmez. Aynı tabandaki satırlar bir dağılımın bütün hücreleri değildir. Hiç yazılmayan bir "diğer" hücre (boş cevap, engel işareti, öteki hatalar, ASN'si bilinmeyen) her zaman vardır. Bu yüzden gizlenen bir hücre çıkarma yapılarak bulunamaz. Yoğunlaşma yüzdeleri küçük sayılarda paydayı ele verebilir (ör. %54,5 = 6/11). Bu yüzden yalnızca paydası basılabilen satırlarda yazılır. |
| ASN numarası | Yalnızca SPK pozitiflerinde ve en az 5 pozitifte ortaksa yazılır. Tümleyeni de en az 5 olmalıdır. Kontrol grubunda hiçbir ASN, sağlayıcı ya da NS adı yazılmaz. NS sağlayıcı adı pozitiflerde de yazılmaz, çünkü NS sunucusu sitenin kendi adının altında olabilir. |
| Yoğunlaşma | En büyük 3 ağın payı ve HHI (payların karelerinin toplamı) yazılır. Birden çok ASN'i olan sitenin ağırlığı ASN'lerine eşit bölünür. Pay ve HHI yalnızca en az 5 farklı ağ ve en az 10 birim varsa yazılır. HHI için aralık hesaplanmadı. |
| Port profili | Yalnızca CDN/bulut dışındaki IP'ler sayılır, çünkü CDN IP'sindeki portlar sitenin değil CDN'indir. 80 ve 443 dışındaki her açık port "80/443 dışında" sayılır. |
| CDN/bulut listesi | Hafta 4'te RIPEstat toplayıcısının kullandığı liste: `RipeStat:CdnAsns` (Cloudflare 13335, Akamai 20940 ve 16625, Fastly 54113, AWS 16509, Google 15169, Microsoft 8075). Satırdaki `cdn_or_cloud` işareti toplama günündeki listeyle yazılmıştı. Bu yüzden işaret ve bugünkü liste birlikte okunur. Biri "CDN" diyorsa IP CDN sayılır. Bilinen sınır: Bu listede olmayan büyük barındırıcılar (Hetzner, OVH, DigitalOcean gibi) "CDN dışı" sayılır. |
| Küme kenarları | Yalnızca SPK pozitifleri kümelenir. Üç tür kenar var. (1) Aynı sertifika: yayıncı ve seri numarasından çıkan veriliş kimliği. (2) Aynı ad gövdesi: soldaki etiket, Türkçe harfler katlanmış, rakamlar ve uçtaki tireler atılmış. Gövde en az 5 karakter olmalı, marka listesindeki sınırla aynı. Benzerlik puanı yoktur, gövdeler birebir aynı olmalı. (3) Aynı IP ya da aynı /24 (IPv6 için /48). Bunun için iki tarafın IP'sinin de ASN'i bilinmeli ve CDN/bulut dışında olmalı. CDN/bulut IP'si hiçbir zaman bağ kurmaz. ASN'i bilinmeyen IP de bağ kurmaz. NS kenarı kullanılmadı (KONTROL_GRUBU_YONTEMI.md 7.5 madde 3 "şimdilik kullanılmaz" olarak kaldı). |
| Kümede görünüm | Her pozitif yalnızca karar gününden önce bilineni görür. Bu, sertifika için `not_before`, ağ için sorgu anı demektir. Ad zaman taşımaz. |
| Bölme | Kümeler ayar ve test bölmesine verilmedi, bölme değişmedi. Komut yalnızca "verilseydi bölmesi değişecek pozitif sayısı"nı basar. Kümeleri bölmeye vermek Kadircan'ın kararıdır. Verilirse kilitli testten önce, sonuç görülmeden verilmelidir. |
| Küme raporu | Çok üyeli kümedeki pozitif sayısı, küme sayısı, boyut dağılımı ve birden çok bültene yayılan küme sayısı yazılır. Tek üyeli küme sayısı ilk satırdan bulunabilir. Bu yüzden çok üyeli küme sayısı 5'ten küçükse toplam küme sayısı da yazılmaz. |

**Bilinen büyük sınır:** Görünüm kuralı katıdır. DNS ölçümü 2026-11-13'te başladı ve bir alan adı ancak listeye girdikten sonra ölçülüyor. Bu yüzden bugün hemen hiçbir pozitifin karar gününden önce DNS, RIPEstat ya da InternetDB kaydı yok. Pozitiflerde ağ satırları ve ağ kenarları büyük olasılıkla boş ya da küçük hücre çıkacak. Kontrollerde de durum benzer. G1, G2 ve G4a'nın referansı "ilk sertifika + gecikme" olduğu için çoğunlukla ölçüm başlamadan öncedir. G3 ve G4b'nin referansı ise çoğunlukla gelecektedir, bu yüzden bu birimler dışarıda kalır. Karardan sonra ölçülen durumu ayrı ve "sinyal değil" etiketli bir bölüm olarak yazmak ayrı bir karardır, burada yapılmadı.

## 2026-11-24: Kurumlara bildirim politikası

Kadircan, ileriye dönük testin hiçbir sonucunu görmeden şu kararları verdi. Ayrıntılar [BILDIRIM_POLITIKASI.md](BILDIRIM_POLITIKASI.md) dosyasında.

- Seçenek B: Eşiği geçen site, resmi kanala Kadircan tarafından elle bildirilir. Bildirilen siteler ana sonuçtan ayrı satırda gösterilir.
- Açık mağdur riski varsa bildirim hemen yapılır, diğerleri test dönemi bitince topluca yapılır.
- Eşik: Dondurulmuş kurallar işaretlemiş olmalı, ayrıca Kadircan pasif kaynaklarda karar verici bir kanıt görmüş olmalı.
- İtirazlar GitHub issue ile alınır. Issue şablonunda alan adı yazılmaması istenir.
- SPK ve USOM bildirim kanalı henüz doğrulanmadı. Doğrulanana kadar hiçbir bildirim yapılmaz.

## 2026-11-24: Karardan sonraki ağ durumu ayrı bölümde

Kadircan, hiçbir ağ sonucu görmeden şunu onayladı: `net-describe` çıktısına, SPK kararından sonra ölçülen ağ durumunu gösteren ayrı bir bölüm eklenir. Bölümün başlığında "sinyal değil, yalnızca betimleme" yazar. Bu bölümdeki hiçbir sayı tespit, erken uyarı ya da precision sonucu olarak okunamaz ve raporda sinyal sonuçlarıyla aynı tabloya konmaz. Kontrol grupları için aynı ölçüm dönemi kullanılır. Küçük hücre kuralları aynen geçerlidir.

## 2026-11-25: Küme kararları ve kanıt zaman çizelgesi aracı

Kadircan, hiçbir sinyal, test ya da küme sonucu görmeden şu üç kararı verdi:

1. **"Bölme değişir mi: evet/hayır" satırı onaylandı.** Bu istisna yalnızca `net-describe` çıktısındaki bu tek satır ve yalnızca SPK pozitifleri içindir. Pozitifler resmi listede olduğu için risk düşüktür. Kontrol gruplarına ve adaylara hiçbir zaman uygulanmaz. Öteki bütün satırlarda küçük hücre kuralı aynen geçerlidir.
2. **Kümeler bölmeye verilmez, bölme değişmez.** Zamana göre bölme (ayar 2026/1–18, test 2026/20–77) korunur. Bunun yerine kilitli testte, önceden kayıtlı bir duyarlılık satırı raporlanır: Test sonucu bir kez bütün test kümesiyle, bir kez de ayar kümesindeki bir pozitifle aynı kümeye düşen test pozitifleri çıkarılarak verilir. İki rakam yan yana yazılır. Fark büyükse bu, grup sızıntısı olarak raporda açıkça belirtilir. Küme kuralı (`PositiveClusters`) bu satır için dondurulan kurallarla birlikte dondurulur.
3. **Kanıt zaman çizelgesi aracı öne alındı.** Sıra: Hafta 48 kontrol grupları, kuralların dondurulması, ileriye dönük testin başlaması, ardından `evidence-report --domain <ad> --as-of <tarih>` komutu. Komut yalnızca veritabanından okur, ağa istek atmaz. "Veri yok" ile "kayıt yoktu" ayrımını korur. Sertifika için hem `not_before` hem CT'ye girdiği zaman yazılır. Herkese açık örnek çıktı yalnızca sentetik veriyle (`example.test`) üretilir. Web arayüzü Hafta 10'da kalır.

## 2026-11-29: Karardan sonraki ağ bölümü, duyarlılık satırı ve dört küçük düzeltme

Bu değişiklikler 2026-11-24 ve 2026-11-25 kararlarını koda geçirir. Hiçbiri bir sonuca bakılarak yapılmadı. Bölme, eşik seçimi, taahhüt biçimi ve kilitli test kuralı değişmedi.

1. **`net-describe` çıktısına karardan sonraki ağ durumu eklendi.** Bölüm en sonda durur, başlığında "sinyal değil, yalnızca betimleme" yazar. Sinyal tablolarıyla birleştirilmez. Hangi ölçümün kullanılacağı şöyle seçilir: Verideki son DoH ölçüm gününde biten 7 günlük ortak bir pencere vardır. Bu pencere bütün gruplar için aynıdır. Her birim için pencere içindeki ve referans gününden sonraki son ölçüm günü alınır. Karar günü hiçbir bölüme girmez, çünkü bülten gün içinde yayımlanır ve o günkü ölçüm engelden önce de sonra da olabilir. Birim başına "karardan sonraki ilk ölçüm" seçilmedi: Böyle olsaydı Ocak'ta karar verilen pozitif ile dün karar verilen pozitif farklı haftalarda ölçülürdü, kontroller de başka günlerde. Fark siteden değil takvimden gelebilirdi. 7 gün seçildi, çünkü InternetDB haftalıktır ve ağ servisi bazı günler durur (ör. kontrol kurulumu). Küçük hücre ve "10'dan az birimde oran yok" kuralı aynen geçerlidir. Penceresi olmayan birim "kayıt yok" sayılmaz, tabana girmez.
2. **Kilitli ve geçmiş test raporuna duyarlılık satırı eklendi.** Rapor recall'u iki kez yazar: bütün test pozitifleriyle ve ayardaki bir pozitifle aynı kümeye düşen test pozitifleri çıkarılarak. Eşik ve tahminler aynıdır, yalnızca pozitif kümesi küçülür. Küme kuralı `PositiveClusters` ile aynıdır, ayrı bir kural yazılmadı. Her pozitif yalnızca kendi karar gününden önce bilineni görür. Küçük hücre kuralı: İki satırın farkından gizli bir sayı bulunabileceği için ikinci satır ancak çıkarılan sayı, kalan sayı ve çıkarılanların isabet hücresi küçük değilse yazılır. "Fark büyük" için önceden sayısal bir sınır yazılmadı. Rapor yalnızca farkı yazar. Bu sınırı kilitli testten önce Kadircan belirlemelidir.
3. **Kontrol kurulumu çakışmayı baştan görür.** Kurulum artık ilk crt.sh sorgusundan önce dört dosyaya bakar: liste, taahhüt açıklaması, açık taahhüt ve manifest. Biri varsa hiçbir sorgu yapılmadan durur. Mesajda yalnızca taahhüt adı yazar, alan adı yazmaz. Önceden bu çakışma yaklaşık 600 sorgudan sonra görülüyordu. Taahhüt adımı yine de başarısız olursa yeni yazılan liste dosyası silinir. Taahhütsüz bir liste geride kalmaz.
4. **`status.sh --check` kontrol kurulumunu tanır.** Kurulum sırasında `network` servisi bilerek durdurulur (crt.sh kilidi). `tools` konteyneri çalışırken durmuş `network` artık konteyner sorunu (kod 3) sayılmaz. Özet satırı "bilgi:" diye yazar, çıkış kodu değişmez. Sağlıksız ya da hiç olmayan `network` yine sorundur. Windows bildirim betiği değişmedi.
5. **G3a deneme kaydı cevaptaki toplam sertifika satırını da yazar.** Böylece ileride bir denemede "boş cevap" ile "cevap dolu ama hedef ayda sertifika yok" ayrılabilir. Hata cevabında sayı "bilinmiyor" (boş) yazılır, 0 yazılmaz. Mevcut deneme kaydı değişmedi ve deneme yeniden çalıştırılmadı. Bir kez kuralı aynen geçerlidir.

## 2026-11-30: Sızıntı ölçütü ve karardan sonraki pencere onaylandı

Kadircan, hiçbir test ya da ağ sonucu görmeden şu iki kararı onayladı:

1. **Grup sızıntısı ölçütü:** Kilitli testteki duyarlılık satırında iki recall değeri yan yana basılır: bütün test kümesi ve ayar kümesiyle aynı kümeye düşen test pozitifleri çıkarılmış küme. İki değerin %95 bootstrap güven aralıkları örtüşmüyorsa raporda "grup sızıntısı var" yazılır. Örtüşüyorsa "grup sızıntısı bu ölçütle görülmedi" yazılır. Sabit bir yüzde puanı sınırı kullanılmaz, çünkü pozitif sayısı az olduğunda sabit bir sınır rastlantıyla aşılabilir. Ölçüt kilitli testten önce koda bağlanır ve sonuca göre değiştirilmez.
2. **Karardan sonraki ağ durumu penceresi:** 7 günlük ortak pencere onaylandı. Pencere verideki son DoH ölçüm gününde biter ve bütün gruplar için aynıdır.

## 2026-12-25: Kontrol kurulumu network'ü durdurmaz, güvenlik ağı ve dört küçük düzeltme

Bu değişiklikler işletim sorunları ve kod okuması sonucu yapıldı. Hiçbiri bir ölçüm sonucuna bakılarak yapılmadı. Bölme, eşik seçimi, kontrol seçim kuralı, taahhüt biçimi, küme kuralı ve kilitli test kuralı değişmedi.

1. **Kurulum crt.sh kilidini bekler, `network` durdurulmaz.** Önceden haftalık kurulum (G3, G4b) ve G3a denemesi crt.sh kilidini bir kez deniyor, alamazsa çıkıyordu. Bu yüzden `network` servisi bütün kurulum boyunca elle durduruluyordu. Bir kurulum yarıda öldürüldü, servis yeniden başlatılmadı ve 3,5 hafta DNS ölçülmedi. Kod okununca şu görüldü: Kilit zaten kaynak başına ayrı ve süreçler arası (PostgreSQL advisory lock). `network` crt.sh kilidini yalnızca kendi crt.sh turu sürerken tutuyor. Artık kurulum kilidi bekliyor: en çok 6 saat, dakikada bir deneyerek, 15 dakikada bir kısa bir satır yazarak. Satırda alan adı yok. Süre `--lock-wait-minutes` ile değişir (0–1440). Süre dolarsa eskisi gibi hiç sorgu atmadan 75 koduyla çıkar. Kurulum sürerken `network`'ün crt.sh turu "kilitli" diye atlanır ve ertesi gün yeniden dener. DNS, RIPEstat, InternetDB ve Wayback turları sürer. Yeni bir kilit tasarımı gerekmedi.
2. **Güvenlik ağı.** `restart: unless-stopped`, elle durdurulmuş konteyneri bilerek başlatmaz. Bu yüzden `status.sh --ensure-network` eklendi. `network` durmuşsa ve kontrol kurulumu çalışmıyorsa servisi başlatır. Bir systemd zamanlayıcısı bunu 15 dakikada bir çağırır. Windows denetimi yerine Ubuntu tarafı seçildi, çünkü Windows bilgisayarı kapalıyken de çalışır. `status.sh` artık "kurulum çalışıyor" demek için yalnızca `tools` konteynerinin komutuna bakıyor: `control-build-*` ya da `control-g3a-trial`. `net-describe` gibi başka bir komut kurulum sayılmaz.
3. **E20 türlere bölündü.** Kurulumlarda crt.sh hata oranı %36–47 çıktı. Tek bir E20 sayısı bunun nedenini göstermiyordu. Artık E20'nin yanında dört sayı daha yazılır: zaman aşımı, 429, 5xx, diğer. Bu dört sayının toplamı E20'ye eşittir. Tür, tekrar denemelerden sonraki son denemenin türüdür. Yalnızca sayım değişti. Hatalı ad eskisi gibi atlanır, seçim değişmedi.
4. **Ölçüm metninde üç düzeltme.**
   - (a) Karardan sonraki ağ bölümünde ASN ve port kaydı 7 günlük pencereyle sınırlı değil. Karardan sonraki en son kayıt kullanılıyor, çünkü InternetDB haftalık. Kural değişmedi, ama bu artık hem bölüm başında hem her IP satırının sınır notunda açıkça yazıyor.
   - (b) Ablasyon her satırda kullanılmayan bir duyarlılık sayısı hesaplıyordu. Bu sayı ağ verisi olmadan hesaplandığı için ana rapordakinden farklıydı ve hiçbir yerde basılmıyordu. Ablasyonda artık hesaplanmıyor. Ana raporda ve kilitli testte hesaplanmaya devam ediyor.
   - (c) 2026-11-30'da onaylanan sızıntı ölçütü artık duyarlılık metnine bağlı. İki recall'un %95 bootstrap aralıkları örtüşmüyorsa "grup sızıntısı var", örtüşüyorsa "grup sızıntısı bu ölçütle görülmedi" yazılır. Uçların değmesi örtüşme sayılır. Eski "fark büyükse" cümlesi kaldırıldı. Raporda iki tür aralık var: küme ve bülten. Karar hangisinin kullanılacağını söylemediği için ölçüt ikisine de ayrı uygulanır ve iki sonuç da yazılır. Hangisinin esas alınacağı kilitli testten önce Kadircan'ın kararıdır. İkinci satır küçük hücre yüzünden gizliyse ölçüt "uygulanmadı" yazar.

**Açık soru (karar Kadircan'ın):** Küme kuralındaki ortak sertifika kenarı, sertifikada kaç ad olduğuna bakmıyor. Çok adlı paylaşımlı bir sertifika birbiriyle ilgisiz pozitifleri aynı kümeye bağlayabilir. Bu kural değiştirilmedi. Önce, kenar üreten sertifikalardaki SAN sayısı dağılımına bakılmalı ve bir sınır gerekiyor mu kilitli testten önce karar verilmeli.

## 2026-12-25: SPK bülten toplayıcısı: aday üretir, etiketi insan onaylar

Bu kayıt yeni bir toplayıcıyı anlatır. Ölçüm kodu, bölme, eşik seçimi, taahhüt biçimi ve kilitli test kuralı değişmedi. Veritabanına yeni bülten ya da yeni etiket girmedi. Tasarım: [SPK_BULTEN_TOPLAYICI.md](research/SPK_BULTEN_TOPLAYICI.md).

**Karar:** Toplayıcı etiket yazmaz. İki komut var:

1. `spk-bulletins-fetch`: Yalnızca `spk.gov.tr` liste sayfasını ve bülten PDF'lerini indirir. Günde en çok bir kez çalışır (Türkiye günü). İki istek arasında en az 5 saniye vardır. Güvenli çekici kullanılır: yalnızca https, yalnızca SPK ana bilgisayarı, her yönlendirmede yeniden denetim, bağlantı anında IP denetimi, boyut sınırı (HTML 2 MB, PDF 20 MB). Daha önce indirilen dosya koşullu istekle denetlenir; değişmediyse yeniden indirilmez. Dosyalar `data/private/spk/pdf/` altına yazılır.
2. `spk-bulletins-extract`: Ağa çıkmaz. PDF'nin metnini okur ve bülten başına bir aday dosyası yazar (`data/private/spk/adaylar/`). `official_actions` tablosuna hiçbir şey yazmaz.

İnsan her `engel` satırına bültenden bakıp `onay` sütununa "evet" ya da "hayır" yazar. Sonra mevcut içe aktarıcı (`import-official-actions --file ...`) yalnızca "evet" yazan `engel` satırlarını yükler. Boş onay reddedilir. Platform, ortak barındırma, liste dışı ve düzeltme şüphesi satırları hiçbir zaman yüklenmez.

**Neden:** Aşama 0 etiketleri iki ayrı incelemeden geçti. Otomatik yazma bu kaliteyi düşürürdü. Karar tarihi bültenden geldiği için birkaç günlük inceleme gecikmesi ölçümü bozmaz.

**Üç zaman ayrı tutulur:** `header_date` PDF'nin ilk sayfasındaki tarihtir ve karar tarihi budur. `first_seen_at` toplayıcının bülteni listede ilk gördüğü andır. `observed_at` satırın veritabanına girdiği andır. Liste sayfasındaki tarih ayrıca saklanır, karar tarihi yerine kullanılmaz. İlk toplu indirmede ve liste tarihinden günler sonra görülen bültenler "geriye dönük" diye işaretlenir.

**Ayrıntı kuralları:**

- **Dosya adı:** Numara dosya adından gevşek okunur. `2026-5.docx.pdf` ve `2026-87-.pdf` de bülten sayılır (Aşama 0 bu yüzden 2026/5'i atlamıştı). Numara PDF'deki başlıkla karşılaştırılır. Uyuşmazsa bülten incelemeye düşer. Yerel dosya adı yalnızca yıl ve numaradan kurulur.
- **Engel listesi:** "erişimin engellenmesi" geçen ve "internet site" içeren cümle aranır. Cümlenin bittiği "verilmiştir" sözcüğünden sonraki satırlar liste olarak okunur. Bölüm harfine ve sayfa numarasına bakılmaz. Kategori yine Aşama 0 kuralıyla bu cümleden okunur.
- **Düzeltme ve geri alma:** Cümlede "kaldırılması", "iptal", "düzeltilmesi", "sehven" gibi bir sözcük varsa liste engel sayılmaz. Satırlar "düzeltme şüphesi" olarak yazılır, silinmez. Aynı numaralı PDF değişirse eski dosya da saklanır ve bülten incelemeye düşer.
- **Platformlar:** İçe aktarıcının platform listesine uygulama mağazaları, eksik sosyal medya ve kısaltma servisleri ve Public Suffix List'te olmayan birkaç ortak barındırma adı eklendi. Ayrıca ortak barındırma kiracısı (PSL'nin özel bölümündeki bir soneğin altındaki ad) artık reddediliyor. Aşama 0'daki 175 kaydın hiçbiri bu iki kurala takılmıyor (yalnızca sayıyla kontrol edildi).
- **Belirsizlik:** Okunamayan PDF, metni olmayan sayfa, adres çıkmayan engel cümlesi, liste içinde adres olmayan satır ve liste dışında geçen resmi olmayan adres "inceleme gerekli" olur. "Engel yok" ile "okunamadı" ayrı durumlardır.
- **Gizlilik:** Komut çıktısında, logda ve metrikte yalnızca sayı ve bülten numarası yazar. Aday dosyasında adresin yolu tutulmaz, yalnızca ana bilgisayar adı tutulur (yol kullanıcı adı taşıyabilir). E-posta adresleri aday olmaz.
- **Hata:** 429, 5xx, zaman aşımı ya da bağlantı hatasında 60 saniye beklenir ve bir kez yeniden denenir. Yine olmazsa o gün bırakılır. Her istek `collection_log` tablosuna zaman, kaynak, ölçüm konumu ve hata türüyle yazılır. Hata "kayıt yok" yazılmaz.

**Kabul denetimi (ağ yok):** Okuyucu, makinede zaten duran 78 Aşama 0 PDF'i üzerinde çalıştırıldı ve yalnızca sayılarla mevcut 175 kayıtla karşılaştırıldı. Başlık 78 bültenin 78'inde okundu. 175 kaydın 175'i bulundu, kategori 175'inde aynı çıktı. Fazladan 3 satır çıktı. 1'i Aşama 0 incelemesinde "kısa bağlantı, belirsiz" diye ayrılmıştı. 2'si alt alan adıdır ve Aşama 0'ın son listesinde yoktur; büyük olasılıkla 2026-11-12 tablosundaki 2 "ortak barındırma alt alanı" satırıdır (bu, elle doğrulanmadı). Bu adların kökleri platform listesinde olmadığı için aday dosyasında "engel" görünürler ve insan "hayır" demelidir. 2026/5 bu denetimde yoktur, çünkü Aşama 0 onu indirmemişti; o dosya biçimi yalnızca sentetik bir testle sınandı.

**Dürüstlük notu:** Okuyucunun üç kuralı bu karşılaştırmaya bakılarak düzeltildi. İlk sürüm 175 kaydın 157'sini buluyordu. Düzeltmeler: cümle sınırı madde başlığında da biter, "internet siteleri ve sosyal medya hesabına erişimin" biçimi de tanınır, liste içindeki madde imli metin satırı listeyi bitirmez. Bu bir ölçüm değil, etiket okuma aracıdır. Karşılaştırılan etiketler zaten donmuştu ve hiçbiri değişmedi. Yine de araç bu 78 bültene göre ayarlandığı için, yeni bültenlerde ne kadar iyi çalıştığı ayrıca bilinmiyor. İnsan onayı bu yüzden zorunlu kalıyor.

**Tasarımla kod arasındaki farklar (kodun güvenlik kuralı izlendi):**

- Tasarım ortak barındırma alanlarının platform listesine eklenmesini önerdi. Ama normalleştirici PSL'nin özel bölümünü de kullanıyor. Bu yüzden bir kiracının "kayıtlı alan adı" kiracının kendisi oluyor ve listeye eklemek işe yaramazdı. Kontrol grubundaki E06 yöntemi kullanıldı: Ad bir de yalnızca ICANN bölümüyle indirgenir, sonuç farklıysa ad bir kiracıdır.
- Tasarım "alan_adi sütununa kayıtlı alan adı yazılsın" diyor. İçe aktarıcı ise sütundaki adı olduğu gibi (normalleştirerek) saklıyor. Toplayıcı bu yüzden `alan_adi` sütununa kayıtlı alan adını yazar, listede geçen ad ayrı bir sütundadır.
- Tasarım "429 ya da 5xx gelirse o günü bırak" diyor. Proje kuralı geri çekilmeli tekrar deneme istiyor. İkisi birleştirildi: bir kez bekleyip tekrar, sonra o gün bırak.
- Güvenli çekici yalnızca metin döndürüyordu. PDF için aynı istek döngüsünü kullanan ham bayt yolu eklendi. SPK çekicisinde arşiv adresine izin yoktur.
- Liste sayfasının HTML yapısı doğrulanmadı. Liste tarihi, bağlantının hep aynı tarafındaki tek tarihten alınır, yoksa boş kalır. 2027 sayfasının adresi doğrulanmadı. Yıl `--year` ile verilir.

**Kadircan'ın kararları (bu kayıtta verilmedi):** 2026/80 ve sonrası ne zaman incelensin (81–89 hiç taranmadı). İsteklerde iletişim adresi olsun mu. Fazla çıkan 3 satırın kökleri platform listesine eklensin mi.

## 2026-12-25: Kilitli test öncesi dört karar (2026/5, sertifika sınırı, sızıntı aralığı, G3'ün rolü)

Dört karar da Kadircan tarafından, sinyallerin ya da ağ betimlemesinin hiçbir sonucu görülmeden verildi. Kod bu kayıttan sonra değişir.

1. **2026/5 pozitiflere eklenir.** Aşama 0 bu bülteni dosya adı farklı olduğu için atlamıştı. Ekleme kural donmadan önce yapılır. Satırları Kadircan bültenden onaylar. Bülten ayar bölümüne (2026/1–18) düşer, test bölümü değişmez. Aşama 0 sayıları yeniden hesaplanır; eski sayı silinmez, yanına tarihli not yazılır. **Neden:** Atlama bir seçim değil, dosya adı hatasıydı. Bilinen bir eksiği bırakmak veriyi yanlış anlatır.
2. **Ortak sertifika kenarı yalnızca en çok 10 adlı sertifikayla kurulur.** Sertifikada 10'dan fazla ad varsa o sertifika iki siteyi bağlamaz. **Neden:** Barındırma firmalarının çok adlı paylaşımlı sertifikaları ilgisiz siteleri aynı kümeye koyar. 10 sayısı bir ölçümden değil, sağduyudan gelir; bu bir sınırdır ve raporda yazar.
3. **Sızıntı ölçütünde birincil aralık bülten düzeyindeki bootstrap aralığıdır.** Küme düzeyindeki aralık yalnızca bilgi olarak basılır. **Neden:** Birincil aralık projenin her yerinde bülten düzeyindedir. İki aralıktan sonuca göre birini seçme yolu kapanır.
4. **G3 yalnızca betimleyicidir.** Yanlış alarm oranı hesaplanmaz; ham sayılar ve grubun neden küçük kaldığı yazılır. Ana yanlış alarm ölçüsü G4'ten gelir. **Neden:** İlk üç haftada (W47–W49) toplam 5 ad seçilebildi. Bu sayıyla verilen oran yanıltıcı olur.

## 2026-12-26: Ağ betimlemesi raporu yalnızca bir kez yayımlanır

**Karar:** `net-describe` çıktısı repoya, panele ya da rapora yalnızca bir kez, kurallar donduktan sonraki sürümüyle girer. Ara çıktılar `data/private/` altında kalır. Yeni veriyle ikinci bir sürüm yayımlanırsa, en az 5 yeni birim eklenmemiş grubun sayıları güncellenmez.

**Neden:** Küçük hücre kuralı tek bir raporu korur, iki raporun farkını korumaz. Araya tek siteli bir bülten girerse iki sayının farkı o sitenin durumunu gösterir. Güvenlik denetiminde bulundu (THREAT_MODEL); gerçek bir sızıntı görülmedi, henüz hiçbir rapor yayımlanmadı.

## 2026-12-26: Not: 10 ad sınırı gerçek SAN sayısını görmüyor

2026-12-25 karar 2 koda geçirilirken bir sınır bulundu. crt.sh sorgusu alan adına göre yapıldığı için kayıtta yalnızca o alan adına uyan adlar var. Elimizdeki sayı gerçek ad sayısının **alt sınırıdır**. 10'dan fazla ad kesin olarak "çok adlı" demektir, 10 ya da altı "az adlı" olduğunu göstermez. 100 adlı bir barındırma sertifikası bizde 2-4 adlı görünüp yine kenar kurabilir. Yani kural, hedeflediği durumun büyük bölümünü kaçırabilir. Bu sınır kodda ve raporda yazıyor. Kural bu kayıtta değişmedi.

**Açık soru (Kadircan'a sorulacak, sonuç görülmeden):** En az iki pozitifte ortak olan sertifikaların bütün ad listesi crt.sh'ten ayrıca çekilsin mi, yoksa sınır yalnızca raporda mı yazsın?

## 2026-12-26: Ortak sertifikaların bütün ad listesi crt.sh'ten çekilir

**Karar (Kadircan, sinyal ve küme sonucu görülmeden):** En az iki pozitifte ortak olan sertifikaların tam kaydı crt.sh'ten kimlik numarasıyla çekilir ve ad sayısı sertifikanın kendisinden okunur. Yukarıdaki açık sorunun cevabıdır. 10 ad sınırı değişmedi.

**Kurallar:**
- Yalnızca ortak sertifikalar sorgulanır. Sitelere istek gitmez. crt.sh hızı ve kilidi öteki toplayıcılarla aynıdır.
- Yalnızca ad **sayısı** saklanır. Adların kendisi saklanmaz, loga ve rapora yazılmaz: Listede SPK kararı olmayan siteler olabilir (Kural 4).
- Tam sayı alınamazsa sertifika "ad sayısı bilinmiyor" sayılır ve kenar kurmaz. İstisna: Elimizdeki alt sınır zaten 10'u aşıyorsa sertifika kesin olarak "çok adlı"dır.
- Çekme, kural donmadan ve kilitli testten önce yapılır.

## 2026-12-26: 10 sınırı DNS adını değil ayrı siteyi sayar

**Karar (Kadircan, sinyal ve küme sonucu görülmeden):** Ortak sertifika kenarı için sınır, sertifikadaki DNS adı sayısına değil **ayrı kayıtlı alan adı** sayısına uygulanır. En çok 10 ayrı site varsa kenar kurulur. 2026-12-25 karar 2'nin sayısı (10) değişmedi, neyin sayıldığı netleşti.

**Neden:** Amaç, ilgisiz siteleri bağlayan ortak barındırma sertifikalarını elemekti. DNS adı sayılsaydı tek bir sitenin 11 alt adını taşıyan sertifika da elenir, gerçek bir bağ kaçardı.

**Sınırlar:** Public Suffix List'in özel bölümündeki barındırma servislerinde her müşterinin alt adı ayrı site sayılır. Bir ad bile çözülemezse site sayısı "bilinmiyor" olur ve kenar kurulmaz. Yalnız istisna aynıdır: Bildiğimiz adlar zaten 10'dan fazla ayrı siteye aitse sertifika kesin olarak "çok siteli"dir.

## 2026-12-26: Haftalık G3 kurulumu 2026-W51'den itibaren bırakılır

**Karar (Kadircan, sinyal sonucu görülmeden):** G3 kurulumu W51'den itibaren çalıştırılmaz. G3, W47'de seçilen 5 adla raporda betimleyici olarak kalır. G4b haftalık kurulumu aynı kuralla sürer.

**Neden:** W48, W49 ve W50'de G3 için 600'er crt.sh sorgusu yapıldı ve hiç ad seçilemedi. G3'ten oran hesaplanmayacağı zaten kararlaştırılmıştı (2026-12-25, karar 4). Her deneme yaklaşık 5,5 saat ve 600 istek harcıyordu. crt.sh'in dakikada 5 istek sınırı olduğu için süre hızlandırılamaz.

**Bedeli:** Zor negatifler (finans kelimeli yeni ve normal siteler) için ölçüm yok. Sistemin en çok yanılabileceği grup budur ve raporda açık bir sınır olarak yazılır. W51'in yarıda kesilen G3 denemesi tekrarlanmaz.

## 2026-12-26: 2026/5 bülteni eklendi

**Karar (Kadircan, sinyal sonucu görülmeden):** Aşama 0'da dosya adı yüzünden kaçan 2026/5 bülteni (karar tarihi 2026-01-29, ayar dönemi) veri setine eklendi. Toplayıcı bültende 12 engel satırı buldu. Kadircan satırlara baktı, 11'ini onayladı, 1'ini reddetti.

- **Reddedilen satır:** Bülten, müşterilerine alt alan adı veren ortak bir servis gibi görünen bir adresin tek bir alt adını listeliyor. Kayıtlı alan adını eklemek, servisin bütün müşterilerini etiketlemek olurdu. "Ortak servis" değerlendirmesi adın yapısına dayanır, servisin kendisinden doğrulanmadı.
- **Bölüm dışı 5 adres** suç duyurusu bölümünde geçiyor, erişim engeli listesinde değil. Yüklenmedi.
- **Yeni toplam:** 186 kayıt, 182 farklı alan adı, 22 bülten (önce 175, 171, 21).
- **Aşama 0 sayıları 2026-12-27'de yeniden hesaplandı** ([ASAMA0_SONUC.md](phase0/ASAMA0_SONUC.md), "Güncelleme"). Sonuç değişmedi.

## 2026-12-27: Bir alan adının sertifika kaydı eski veritabanından taşındı

**Karar (Kadircan, sinyal sonucu görülmeden):** 2026/49'daki bir alan adı (test dönemi) için Ubuntu'dan yapılan 8 crt.sh denemesi başarısız oldu (404, 502 ve zaman aşımı). Aşama 0'da, 2026-11-12'de alınan cevap Windows'taki eski veritabanında duruyordu. Bu kayıt Ubuntu'ya kopyalandı.

- **Taşınan:** 3.730 sertifika, alan adı bağları ve bir toplama günlüğü satırı. 14 sertifika Ubuntu'da zaten vardı, onlara yalnızca bağ eklendi.
- **İz:** Toplama tarihi ve ölçüm yeri (`lab-local`) özgün hâliyle duruyor. Kayıt bugün toplanmış gibi görünmez.
- **Neden:** Kayıt olmadan bu alan adı, veri aslında elimizdeyken "bilinmiyor" sayılacaktı.
- **Sınır:** Kopyalama elle yazılmış bir SQL işlemiyle, bir kez yapıldı. Kayıt sayısı işlem içinde denetlendi.

## 2026-12-31: Dondurma öncesi dört karar

Kadircan verdi. Hiçbir sinyal, eşik ya da ağ sonucu görülmeden yazıldı. Eksiklerin tam listesi: [DONDURMA_KONTROL.md](evaluation/DONDURMA_KONTROL.md).

1. **Kilitli testin yöntemi:** Sinyallerin toplamı (`sum`): baseline, brand, new-cert-lexicon, cert-burst. Bedeli: Kilitli testte basit yöntemle kıyas yapılamaz. Kıyas geçmiş veri testinde kalır.
2. **Eşik:** Dondurmadan önce, yalnızca ayar verisinden ve yalnızca G4 kontrollerinden hesaplanır. Bunun için yalnızca eşiği ve ayar sayılarını basan ayrı bir komut yazılacak. Test sonucunu da basan `eval-run --mode Historical` bu iş için kullanılmaz. Eşik kurallarla birlikte dondurulur.
3. **Zaman:** G4b'nin 700'e ulaşması beklenmez. 2026-W52 üyeleri girince dondurulur (yaklaşık 276 üye). Raporda hedef değil, ulaşılan boyut yazılır. Bedeli: Yanlış alarm oranının aralığı daha geniş olur.
4. **Taban oran:** Dondurmadan önce tarafsız örneklemden bir kez ölçülmesi denenir. Veri yetmezse 0,001 kalır ve raporda "varsayım, ölçülmedi" diye yazılır.

**Kodda uygulanmamış yazılı kurallar.** Bunlar yeni karar değildir, yöntem belgesinde zaten yazılıydı. Dondurmadan önce kodlanacak:

- Kilitli test ve eşik, F tarihinde dondurulmuş kontrol üyeleriyle çalışır. F'den sonra eklenen üye bunları değiştiremez.
- F'den önce görülen G4b üyeleri yalnızca ayar tarafındadır.
- Pozitifle bağlı kontroller ana yanlış alarm oranına girmez, ayrı raporlanır. (Aynı gün değişti: uygulanmayacak, aşağıdaki "Dondurma kodu" kaydı.)

## 2026-12-31: DNS takvim gününe göre çalışır, ağ ön kontrolü eklendi, SERVFAIL satırı korunur

**Karar (Kadircan onayladı):** DNS toplayıcısındaki üç hata düzeltildi. Sinyal kuralı, eşik ve ölçüm mantığı değişmedi.

1. **Takvim:** DNS, RIPEstat ve InternetDB ayrı bir döngüde çalışır; crt.sh ve Wayback onları bekletmez. Servis 5 dakikada bir uyanır ve bugünün DNS'i bitmediyse tur başlatır. Pozitifler UTC günü başına bir kez cevap alır (`measured_on` UTC günüdür). Kontrol üyeleri haftada bir, kendi Türkiye gününde sorulur. Cevap alamayan alan adı günde en çok 3 kez, en az 2 saat arayla denenir. 12 saatten uzun süren tur bitirilir ve hedefler yeniden seçilir.
2. **Satır değiştirme:** Aynı gün aynı soru için satır yalnızca daha bilgili bir sonuçla değişir: cevap yok < çözücünün hata cevabı (ör. SERVFAIL) < bilinen cevap. Aynı basamakta günün ilk satırı kalır.
3. **Ağ ön kontrolü:** Her turdan önce iki çözücü üç yoldan `example.com` ile denenir. Bir yol bile cevap getirmezse tur başlamaz ve satır yazılmaz; 30 dakika sonra yeniden denenir. Tur ortasında ağ değişirse o alan adının satırları atılır ve tur durur. Sertifika doğrulaması kapatılmaz.

**Neden:** Eski döngü bütün kaynaklar bittikten 24 saat sonra uyanıyordu. Geç biten bir cumartesi turu yüzünden 2026-12-27 pazar günü hiç DNS ölçülmedi ve pazarın kontrol üyeleri kaçtı. 2026-12-28'de 17 alan adı yeniden denenirken SERVFAIL satırlarının yerine yerel zaman aşımı yazıldı. Aynı gün bilgisayar 1.1.1.1'i engelleyen bir ağdaydı ve hatalar ev konumu etiketiyle kaydedildi.

**Sınırlar:**

- Ön kontrol yalnızca erişilebilirliğe bakar, konumun ev olduğunu kanıtlamaz. Engelsiz başka bir ağdaki ölçüm yine ev etiketiyle yazılır.
- 2026-12-27'nin eksik günü ve 2026-12-28'de değişen satırlar geri gelmez.
- Sürekli açık bir makinede kontrol üyeleri 00:00'da, pozitifler 03:00'te (TR) ayrı turlarda ölçülür. Kontrollerin `measured_on` günü bir önceki UTC günü olabilir.
- Cevap alamayan alan adlarının günlük deneme sayısı arttı (en çok 3). İki grupta da aynı kural geçerlidir.

**Reddedilen seçenekler:** 20 saatlik önbelleği kısaltmak (kayma sürerdi). Kontrol üyelerini 03:00'e kadar bekletmek (makine yalnızca 00:00-03:00 arasında açıksa üye o hafta kaçardı).

## 2026-12-31: Dondurma kodu: veri kesimi, dondurulmuş eşik ve özetler

Hiçbir sinyal, eşik ya da test sonucu görülmeden yazıldı. Yeni komut gerçek veride henüz çalıştırılmadı.

1. **Veri kesimi (`dataCutoff`):** Eşik ve geçmiş veri testi yalnızca bu ana kadar sisteme girmiş kayıtlarla çalışır. Kesim F'den önce olmak zorundadır. Kontrol üyesinde `assigned_at` alanına bakılır, haftaya bakılmaz, çünkü bir hafta geç kurulabilir.
2. **Eşik komutu:** `eval-threshold` yalnızca ayar birimlerini puanlar. Eşiği, ayar sayılarını ve özetleri basar. Test sonucu basmaz, kilitli test hakkını kullanmaz.
3. **Dondurulan değerler:** Eşik, kural özeti ve iki veri özeti yapılandırmaya yazılır. Kilitli test bunları kilitten önce yeniden hesaplar. Biri tutmazsa durur ve hak harcanmaz. Geçmiş veri testi de aynı eşikle çalışır.
4. **Erken çalıştırma:** F+28 dolmadan kilitli test başlamaz, hak harcanmaz.
5. **F'den sonra eklenen kontrol üyesi** eşiği ve kilitli testi değiştirmez, yalnızca ileriye dönük teste girer.
6. **G4b (Kadircan onayladı, 2026-12-31):** Referansı F'den önce olan üye yalnızca ayardadır. Referansı [F, F+28] içinde olan üye 2026-11-16 kararına göre kilitli teste girer. Aynı üye eşikte kullanılmaz.
7. **Uygulanmayan kural (Kadircan'ın kararı, 2026-12-31):** Pozitifle bağlı kontroller ayrılmaz ve raporda "uygulanmadı" diye yazılır. Kontrol için hangi tarihe kadarki verinin ve hangi bağların kullanılacağı yöntemde yazılı değildi. Bedeli: Bağlı bir kontrol alarm verirse yanlış alarm sayılır, oran biraz yüksek çıkabilir.

**Sınırlar:** Özet, sinyal kodunun değiştiğini göstermez, onu commit gösterir. Kesimden önceki bir satır silinir ya da eski tarihle elle eklenirse özet tutmaz ve kilitli test durur. F günü veritabanı yedeğinin SHA-256'sı da saklanır.

## 2027-01-01: Taban oran yeterlilik denetimi ve kilitli testin ortamı

Hiçbir sinyal, eşik ya da test sonucu görülmeden yazıldı. Örneklemin toplam büyüklüğü (yaklaşık 2,8 milyon ad) ve akışın Kasım 2026'da başladığı önceden biliniyordu. Komut gerçek veride henüz çalıştırılmadı.

1. **Yeterlilik kuralı (Kadircan onayladı, 2027-01-01, komut çalışmadan önce):** Taban oran ancak üç koşul birlikte sağlanırsa ölçülmüş sayılır: (a) akışın en az 30 günü, veri kesiminden 380 günden daha eski; (b) her örnek adının ilk sertifika tarihi biliniyor; (c) bu eski dönemde en az 10 pozitif var.
2. **Beklenen sonuç:** Koşul (a) bugün sağlanamaz, çünkü akış Kasım 2026'da başladı. 2026-12-31 kararına göre taban oran 0,001 kalır ve raporda "varsayım, ölçülmedi" yazılır.
3. **Neden kısa yol kullanılmadı:** Örneklemdeki `first_not_before`, sitenin ilk sertifikası değil, bizim gördüğümüz ilk sertifikadır. Eski bir site sertifikasını yenileyince yeni görünür. Gerçek tarihi sormak 2,8 milyon ad için yaklaşık 486 gün sürer.
4. **Komut:** `base-rate-check` yalnızca sayıları ve kuralın sonucunu basar, oran hesaplamaz. Eşikten önce çalışır, çünkü taban oran kural özetine girer.
5. **Kilitli testin ortamı:** Ayrı `locked` servisi. İnterneti yoktur. Depo salt okunurdur, `.git` içinde yalnızca `worktrees` ve `fraud-lab` yazılabilir. Hiçbir kilitli test denetimi gevşetilmedi. Uydurma veriyle uçtan uca denendi, Ubuntu'da henüz denenmedi.
6. **Prova:** Dondurma commit'inden hemen sonra aynı komut bir kez çalıştırılır. F+28 dolmadığı için kilitten önce durur ve hak harcamaz.
7. **Günlük alarm (Kadircan'ın kararı):** `dailyNewDomains` boş kalır. Rapor günlük alarm sayısı vermez, yalnızca yanlış alarm oranını verir.
8. **0,001'in sınırı (Kadircan'ın kararı):** Bu değer yöntemde "adında anahtar kelime geçen yeni siteler" için düşünülmüştü. Bütün yeni siteler için gerçek oran büyük olasılıkla daha düşüktür. Rastgele kontrol grubuyla (G4) hesaplanan precision bu yüzden iyimser olabilir. Bu not her precision değerinin yanında yazılır.

## 2027-01-01: 2026/80 ve 2026/85 bültenlerinin onayı

- **2026/80 (7 kayıt):** Kadircan bülten PDF'ine bakıp yedisini de onayladı.
- **2026/85 (1 kayıt):** Kadircan bu bültene kendisi bakmadı, kontrolü devretti. Aday satırı, PDF'ten ayrıca çıkarılan metinle karşılaştırıldı ve aynı çıktı. Bu kayıtta elle insan incelemesi yoktur.
- İki bültende başka engel listesi ya da engeli kaldıran bir düzeltme bulunmadı (metin aramasıyla).
- Kayıtlar 52. hafta kontrol kurulumu bittikten sonra yüklenir, çünkü kurulum SPK listesini kullanır.
- **Etkisi:** Bu bültenler ayar (2026/1-18) ve geçmiş test (2026/20-77) aralıklarının dışındadır, iki bölmeye de girmezler. Yüklenmelerinin nedeni, listedeki bir sitenin kontrol grubunda kalmamasıdır.

## 2027-01-01: Dondurma öncesi denetim ve altı karar

**Neden:** Dondurmadan önce kod, güvenlik, ölçüm ve belgeler baştan sona incelendi. Ölçümün bu hâliyle bazı sayıları veremeyeceği görüldü. Kararları Kadircan verdi. Karar anında hiçbir sinyal, eşik ya da test sonucu görülmemişti. Kararlar koddan önce yazıldı.

1. **Ana sonuç geçmiş veri testidir** (48 site, 2026/20-77). Raporda adı "geriye dönük test"tir, "kör test" denmez, çünkü bu siteler bültenlerden elle incelendi ve adları görüldü. Oran her zaman güven aralığıyla yazılır. Neden: Kilitli testte çok az site beklenir, 48 sitede de aralık geniştir.
2. **Kilitli test süresi sabit 120 gündür** (önceden 28). Pencere [F, F+120] olur. Neden: SPK'nın son hızıyla (27 Ekim'den beri yaklaşık 66 günde 8 site) 28 günde 3-5 site beklenir, oran için en az 10 gerekir. 120 günde yaklaşık 15 beklenir, garanti değildir. 10'a ulaşmazsa süre uzatılmaz, oran yerine ham sayı yazılır. Önceki kararlarda geçen "F+28" bundan sonra "F+120" okunur.
3. **Temel kelimeler (`baseline`) toplam puandan çıkar.** Toplam: `brand`, `new-cert-lexicon`, `cert-burst`. `baseline` yalnızca kıyas için ayrı çalışır. 2026-12-31 kararının 1. maddesi bu noktada değişir. Neden: 8 temel kelimenin sekizi de finans sözlüğünde var, aynı kelime iki kez sayılıyordu. Bedeli: Sertifikası yeni sayılmayan bir sitede temel kelime artık tek başına puan vermez.
4. **Az alarmda sayı gizlenmez.** Kontrol gruplarında 5'ten az alarm varsa ham sayı ve tek cümlelik üst sınır birlikte yazılır (örnek: "300 sitede 2 alarm, en fazla %X"). Neden: Eski kural, sistem iyi çalıştığında yanlış alarm oranını gizliyordu. Site adı yine hiçbir yerde yazılmaz.
5. **G4b'de yeni site yok.** 276 üyenin hiçbiri 28 günden yeni değil, pozitiflerin ise %23'ü karar anında yeniydi. Nedeni en fazla 1 gün araştırılır. Çözülmezse raporda "yeni sitelerde yanlış alarm ölçülmedi" diye sınır yazılır. (Aynı gün araştırıldı, çözülmedi, sınır olarak kalır. Sayılar: KONTROL_GRUBU_YONTEMI.md değişiklik kaydı.)
6. **2026/80 ve 2026/85 geçmiş teste girmez.** Neden: Bu 8 sitenin adları kurallar donmadan görüldü. Geçmiş test aralığı 2026/77'de biter.

**Birlikte düzeltilen açıklar:** Gizli dosyaların şifreli yedeği yoktu. Kilitli testin sonucu geçmiş kipinden görülebiliyordu, kilit yalnızca tek kopyada geçerliydi ve sonuç dosyaya yazılmadan hak harcanabiliyordu. Kontrol sitelerinin sertifikaları bir kez toplanıyordu, pozitiflerinki yenileniyordu. Artık ikisi aynı yöntemle ve aynı tarihe kadar toplanır. Yılbaşında bülten toplayıcı eski yılın son bültenlerini kendiliğinden almıyordu.

**Uygulama ayrıntıları (koddan önce yazıldı):**

- **Sayı gösterimi:** Genel yakalama satırında ve kontrol grubu satırlarında ham sayı her zaman yazılır. Kontrolde 5'ten az alarm varsa yanına tek yönlü %95 kesin (Clopper-Pearson) üst sınır yazılır. Geriye dönük testte yakalama oranının aralığı sayı küçükken de yazılır. Alt grup kırılımlarındaki ve ağ tablolarındaki küçük hücre kuralı değişmez.
- **Geçmiş kip:** Test aralığı 2026/77'yi geçemez (kodda sabit). Dondurma bloğu, izlenen bir yapılandırma ve temiz bir depo olmadan çalışmaz. Her çalıştırma kaydedilir.
- **Kilit:** Kayıt dosyanın yanında veritabanında da tutulur. Aynı veritabanına bağlanan başka bir kopya testi yeniden "ilk kez" çalıştıramaz. Commit'teki `docs/LOCKED_RUNS.txt` de okunur.
- **Yarıda kesilme:** Rapor önce kalıcı olarak kaydedilir, sonra ekrana basılır. Kesilen çalıştırma ancak hiçbir rapor kaydedilmediyse ve commit ile yapılandırma özeti aynıysa sürdürülebilir. Bu, hakkın ikinci kez kullanılması sayılmaz, çünkü kimse sonuç görmemiştir. Her deneme yine kaydedilir ve raporda yazar.
- **Yedek:** Şifreli yedek harici diske alınır. Parola yalnızca terminalde girilir, hiçbir dosyada durmaz.
- **Lisans:** MIT.
