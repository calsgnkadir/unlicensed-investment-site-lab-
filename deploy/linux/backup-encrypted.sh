#!/usr/bin/env bash
# Şifreli tam yedek: veritabanı, data/private, .env, secrets ve kilitli test kaydı TEK dosyada.
# Kullanım: ./backup-encrypted.sh [eklenecek başka klasör ...]
# Parola yalnızca terminalde sorulur; dosyaya, komut satırına ya da günlüğe yazılmaz. Unutulursa yedek açılamaz.
# Çıkan .gpg dosyasını harici diske kopyalayın; aynı diskteki yedek, disk bozulunca işe yaramaz.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$SCRIPT_DIR/../.." && pwd)"
ENV_FILE="$SCRIPT_DIR/.env"
BACKUP_DIR="${BACKUP_DIR:-$HOME/fraud-lab-backups}"

fail() { printf '[hata] %s\n' "$*" >&2; exit 1; }
info() { printf '[bilgi] %s\n' "$*"; }
compose() { docker compose -f "$SCRIPT_DIR/docker-compose.ct.yml" --env-file "$ENV_FILE" "$@"; }

[ -f "$ENV_FILE" ] || fail ".env yok."
[ -d "$REPO_DIR/data/private" ] || fail "data/private yok."
command -v gpg >/dev/null || fail "gpg kurulu değil."
for extra in "$@"; do [ -d "$extra" ] || fail "Klasör yok: $extra"; done

printf 'Yedek parolası (en az 12 karakter, yazarken görünmez): '
IFS= read -rs pass; printf '\n'
[ "${#pass}" -ge 12 ] || fail "Parola en az 12 karakter olmalı."
printf 'Parola (tekrar): '
IFS= read -rs again; printf '\n'
[ "$pass" = "$again" ] || fail "Parolalar aynı değil."
unset again

umask 077
mkdir -p "$BACKUP_DIR"
chmod 700 "$BACKUP_DIR"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
final="$BACKUP_DIR/fraud_lab_tam_${stamp}.tar.gpg"
stage="$(mktemp -d "$BACKUP_DIR/.hazirlik.XXXXXX")"
trap 'rm -rf -- "$stage"; rm -f -- "$final.partial"' EXIT

# Toplayıcılar çalışırken satır eklenir. Sayım dökümden önce ve sonra alınır; geri yüklenen sayı ikisinin arasında olmalı.
counts() {
    compose exec -T db psql -U fraud_lab -d fraud_lab -v ON_ERROR_STOP=1 -Atc \
        "select table_name || '=' || (xpath('/row/n/text()', query_to_xml(format('select count(*) as n from %I.%I', table_schema, table_name), false, true, '')))[1]::text
         from information_schema.tables where table_schema = 'public' and table_type = 'BASE TABLE' order by 1" </dev/null
}

info "Veritabanı dökülüyor."
counts >"$stage/sayim-once.txt"
[ -s "$stage/sayim-once.txt" ] || fail "Tablo sayıları okunamadı."
compose exec -T db pg_dump -U fraud_lab -d fraud_lab --format=custom --compress=6 --no-owner </dev/null >"$stage/veritabani.dump"
counts >"$stage/sayim-sonra.txt"
compose exec -T db pg_restore --list >/dev/null <"$stage/veritabani.dump" || fail "Döküm okunamıyor."

info "Gizli dosyalar kopyalanıyor."
mkdir "$stage/depo" "$stage/ek"
cp -a "$REPO_DIR/data/private" "$stage/depo/data-private"
cp -a "$ENV_FILE" "$stage/depo/env"
if [ -d "$SCRIPT_DIR/secrets" ]; then cp -a "$SCRIPT_DIR/secrets" "$stage/depo/secrets"; fi
if [ -d "$REPO_DIR/.git/fraud-lab" ]; then cp -a "$REPO_DIR/.git/fraud-lab" "$stage/depo/git-fraud-lab"; fi
n=0
for extra in "$@"; do n=$((n + 1)); cp -r "$extra" "$stage/ek/$n"; done
git -C "$REPO_DIR" rev-parse HEAD >"$stage/commit.txt"
# Liste önce bellekte kurulur: dosya aynı klasöre yazılırken kendisi de taranmasın.
sums="$(cd "$stage" && find . -type f -print0 | sort -z | xargs -0 sha256sum)"
printf '%s\n' "$sums" >"$stage/SHA256SUMS"

info "Şifreleniyor (AES-256)."
tar -C "$stage" -cf - . | gpg --batch --yes --quiet --no-symkey-cache --pinentry-mode loopback --passphrase-fd 3 \
    --symmetric --cipher-algo AES256 --s2k-mode 3 --s2k-digest-algo SHA512 --s2k-count 65011712 --compress-algo none \
    -o "$final.partial" 3< <(printf '%s' "$pass")

info "Yedek geri açılarak denetleniyor."
gpg --batch --quiet --no-symkey-cache --pinentry-mode loopback --passphrase-fd 3 -d "$final.partial" \
    3< <(printf '%s' "$pass") | tar -tf - >/dev/null || fail "Yedek geri açılamadı."
mv "$final.partial" "$final"
(cd "$BACKUP_DIR" && sha256sum "$(basename "$final")" >"$(basename "$final").sha256")
info "Tamam: $final ($(du -h "$final" | cut -f1)), $(wc -l <"$stage/SHA256SUMS") dosya."
info "Şimdi .gpg ve .sha256 dosyalarını harici diske kopyalayın, sonra ./restore-check.sh ile deneyin."
