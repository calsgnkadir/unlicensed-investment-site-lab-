#!/usr/bin/env bash
# Şifreli yedeğin geri yükleme provası. Çalışan veritabanına ve depoya DOKUNMAZ: ağı olmayan geçici bir PostgreSQL açar,
# dökümü oraya yükler, tablo sayılarını ve dosya özetlerini karşılaştırır, sonra her şeyi siler.
# Kullanım: ./restore-check.sh <fraud_lab_tam_....tar.gpg>
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
fail() { printf '[hata] %s\n' "$*" >&2; exit 1; }
info() { printf '[bilgi] %s\n' "$*"; }

[ $# -eq 1 ] && [ -f "$1" ] || fail "Kullanım: ./restore-check.sh <yedek.tar.gpg>"
image="$(sed -n 's/^ *image: *\(postgres:[^ ]*\).*/\1/p' "$SCRIPT_DIR/docker-compose.ct.yml" | head -n 1)"
[ -n "$image" ] || fail "PostgreSQL imajı compose dosyasında bulunamadı."

printf 'Yedek parolası: '
IFS= read -rs pass; printf '\n'

umask 077
work="$(mktemp -d "${TMPDIR:-$HOME}/.fraud-lab-prova.XXXXXX")"
name="fraud-lab-prova-$$"
trap 'docker rm -f -v "$name" >/dev/null 2>&1 || true; rm -rf -- "$work"' EXIT

gpg --batch --quiet --no-symkey-cache --pinentry-mode loopback --passphrase-fd 3 -d "$1" \
    3< <(printf '%s' "$pass") | tar -C "$work" -xf - || fail "Yedek açılamadı (parola yanlış ya da dosya bozuk)."
unset pass
(cd "$work" && sha256sum --quiet -c SHA256SUMS) || fail "Dosya özetleri tutmuyor."
info "$(wc -l <"$work/SHA256SUMS") dosyanın özeti tutuyor."

# Yerel sokette "trust": Konteynerin ağı yok, içindeki veri birazdan siliniyor.
docker run -d --name "$name" --network none -e POSTGRES_HOST_AUTH_METHOD=trust -e POSTGRES_USER=fraud_lab \
    -e POSTGRES_DB=fraud_lab "$image" >/dev/null
# İlk açılışta sunucu kurulum için bir kez kapanıp açılır; TCP yalnızca asıl açılışta dinlenir.
for _ in $(seq 1 60); do
    if docker exec "$name" pg_isready -q -h 127.0.0.1 -U fraud_lab -d fraud_lab; then ready=1; break; fi
    sleep 1
done
[ "${ready:-0}" = 1 ] || fail "Geçici PostgreSQL açılmadı."
docker exec -i "$name" pg_restore -U fraud_lab -d fraud_lab --no-owner --single-transaction --exit-on-error \
    <"$work/veritabani.dump" || fail "Döküm geri yüklenemedi."

bad=0; tables=0
while IFS='=' read -r table before; do
    after="$(sed -n "s/^${table}=//p" "$work/sayim-sonra.txt")"
    got="$(docker exec "$name" psql -U fraud_lab -d fraud_lab -Atc "select count(*) from public.\"$table\"" </dev/null)"
    low=$before; high=$after
    if [ "$after" -lt "$before" ]; then low=$after; high=$before; fi
    tables=$((tables + 1))
    if [ "$got" -lt "$low" ] || [ "$got" -gt "$high" ]; then bad=$((bad + 1)); printf '[uyumsuz] %s: %s, beklenen %s-%s\n' "$table" "$got" "$low" "$high"; fi
done <"$work/sayim-once.txt"
[ "$bad" -eq 0 ] || fail "$bad tabloda sayı tutmuyor."
info "$tables tablonun satır sayısı tutuyor."
info "Prova başarılı. Geçici veritabanı ve açılan dosyalar siliniyor."
