#!/bin/sh
# Server helper for one SellEase stack. Run it from the stack's folder, for example /opt/sellease/albadar.
#   ./sellease.sh pull                    download the deployed version's images
#   ./sellease.sh up                      start or update to the deployed version (no database changes)
#   ./sellease.sh migrate                 back up, then apply database changes (run by the "Migrate database" workflow)
#   ./sellease.sh create-admin USER "NAME"  create an Admin; you type the password, it is not shown
#   ./sellease.sh reset-password USER     new password for a sign-in (you type it); also unlocks it and switches it on
#   ./sellease.sh backup                  save the database now (kept 7 days here, and copied to Spaces)
#   ./sellease.sh backups                 list the backups here and in Spaces
#   ./sellease.sh restore FILE            put a backup back (replaces ALL current data; asks you to confirm)
#   ./sellease.sh load-demo               demo designs, factories and customers (staging only)
#   ./sellease.sh wipe-staging            delete all data on staging and start again (staging only)
#   ./sellease.sh status | logs           what is running / recent API messages
set -eu
cd "$(dirname "$0")"
[ -f .env ] || { echo "No .env here. Copy .env.example to .env and fill it in first."; exit 1; }
IMAGE_TAG=$(cat .image-tag 2>/dev/null || echo latest)
export IMAGE_TAG
# The backup commands need the stack name and the Spaces settings from .env.
set -a
. ./.env
set +a

has_spaces() { [ -n "${SPACES_BUCKET:-}" ] && [ -n "${SPACES_KEY:-}" ] && [ -n "${SPACES_SECRET:-}" ]; }

# Runs "aws s3 ..." against Spaces in a throwaway container; the keys travel as environment variables,
# never on the command line. Files are exchanged through ./backups.
s3() {
  (
    export AWS_ACCESS_KEY_ID="$SPACES_KEY" AWS_SECRET_ACCESS_KEY="$SPACES_SECRET"
    docker run --rm -e AWS_ACCESS_KEY_ID -e AWS_SECRET_ACCESS_KEY -e AWS_DEFAULT_REGION=us-east-1 -e HOME=/tmp \
      --user "$(id -u):$(id -g)" -v "$PWD/backups:/backups" \
      amazon/aws-cli:2.17.0 --endpoint-url "$SPACES_ENDPOINT" s3 "$@"
  )
}
remote="backups/${STACK}"

case "${1:-}" in
  pull)          docker compose pull api web ;;
  up)            docker compose up -d --remove-orphans ;;
  migrate)
    # A copy of the database from just before the change, kept on this Droplet.
    BACKUP_LABEL=before-migrate NO_UPLOAD=1 "$0" backup
    docker compose run --rm -T api migrate ;;
  create-admin)  shift; docker compose run --rm api create-admin "$@" ;;
  reset-password) shift; docker compose run --rm api reset-password "$@" ;;
  load-demo)     docker compose run --rm -T api load-demo ;;
  wipe-staging)
    docker compose stop api
    docker compose run --rm -T api wipe-staging
    docker compose up -d api ;;
  status)        docker compose ps ;;
  logs)          docker compose logs --tail 100 api ;;

  backup)
    mkdir -p backups
    file="backups/${STACK}-$(TZ=Asia/Karachi date +%Y-%m-%d_%H%M%S)${BACKUP_LABEL:+-$BACKUP_LABEL}.dump"
    # The copy must also read back as a complete backup, or it doesn't count.
    if ! docker compose exec -T db pg_dump -U sellease -d sellease --format=custom > "$file.part" || [ ! -s "$file.part" ] \
      || ! docker compose exec -T db pg_restore --list < "$file.part" > /dev/null; then
      rm -f "$file.part"
      echo "Backup FAILED: is the database running? (./sellease.sh status)"
      exit 1
    fi
    mv "$file.part" "$file"
    echo "Saved $file ($(du -h "$file" | cut -f1))"
    # Copies on this Droplet are kept for 7 days.
    find backups -name '*.dump' -mtime +7 -delete
    if [ "${NO_UPLOAD:-}" = 1 ]; then
      :
    elif has_spaces; then
      # In Spaces: one file per day of the month (a rolling 31 days), plus the 1st of each month kept for good.
      day=$(TZ=Asia/Karachi date +%d)
      s3 cp --only-show-errors "/$file" "s3://$SPACES_BUCKET/$remote/daily-$day.dump"
      if [ "$day" = 01 ]; then
        s3 cp --only-show-errors "/$file" "s3://$SPACES_BUCKET/$remote/monthly-$(TZ=Asia/Karachi date +%Y-%m).dump"
      fi
      echo "Copied to Spaces: $SPACES_BUCKET/$remote/daily-$day.dump"
      # Optional: tell a monitoring service (BACKUP_PING_URL in .env) that tonight's backup worked.
      if [ -n "${BACKUP_PING_URL:-}" ]; then curl -fsS -m 10 --retry 3 "$BACKUP_PING_URL" >/dev/null; fi
    else
      echo "No Spaces settings in .env: this backup is kept on this Droplet only."
    fi ;;

  backups)
    echo "On this Droplet (backups/):"
    ls -lh backups/*.dump 2>/dev/null || echo "  none"
    if has_spaces; then
      echo "In Spaces ($SPACES_BUCKET/$remote/):"
      s3 ls "s3://$SPACES_BUCKET/$remote/" || true
    fi ;;

  restore)
    name=${2:-}
    [ -n "$name" ] || { echo "Usage: ./sellease.sh restore FILE   (a name from ./sellease.sh backups)"; exit 1; }
    name=$(basename "$name")
    mkdir -p backups
    if [ ! -f "backups/$name" ]; then
      has_spaces || { echo "backups/$name not found."; exit 1; }
      echo "Downloading $name from Spaces..."
      s3 cp --only-show-errors "s3://$SPACES_BUCKET/$remote/$name" "/backups/$name"
    fi
    printf 'This REPLACES ALL DATA in %s with backups/%s.\nType  RESTORE %s  to go ahead: ' "$STACK" "$name" "$STACK"
    read -r answer
    [ "$answer" = "RESTORE $STACK" ] || { echo "Not restored."; exit 1; }
    # Keep what is there now, in case this was the wrong backup.
    BACKUP_LABEL=before-restore NO_UPLOAD=1 "$0" backup
    docker compose stop api
    if docker compose exec -T db pg_restore -U sellease -d sellease --clean --if-exists --no-owner --single-transaction < "backups/$name"; then
      docker compose up -d api
      echo "Restored $name."
    else
      docker compose up -d api
      echo "Restore FAILED; nothing was changed. The data is as it was."
      exit 1
    fi ;;

  *)             sed -n '2,13p' "$0"; exit 1 ;;
esac
