#!/usr/bin/env bash
# Lets friends use the site for a while, on a public address.
#   ./share.sh on [hours]          default 3, at most 24
#   ./share.sh on [hours] random   a random Cloudflare address instead of PUBLIC_HOST
#   ./share.sh off
#   ./share.sh status
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"

stop_timer() {
  if [[ -f .share-timer ]]; then
    local timer waiting
    timer="$(cat .share-timer)"
    waiting="$(pgrep -P "$timer" || true)"
    # The timer goes before its sleep: with only the sleep gone, it would carry on and turn sharing off.
    kill -9 "$timer" 2>/dev/null || true
    [[ -z "$waiting" ]] || kill $waiting 2>/dev/null || true
    rm -f .share-timer
  fi
}

off() {
  stop_timer
  docker compose --profile share rm --stop --force guests public tunnel >/dev/null 2>&1
  rm -f .share-until
}

# Prints the public address once it is ready.
find_address() {
  if [[ "$1" == tunnel ]]; then
    docker compose logs tunnel 2>/dev/null | grep -oE 'https://[a-z0-9-]+\.trycloudflare\.com' | tail -1
  else
    # Asks a public DNS server, because Tailscale's own would answer with the private address.
    curl -fs -m 8 -o /dev/null --doh-url https://1.1.1.1/dns-query "https://$host/health" && echo "https://$host"
  fi
}

case "${1:-status}" in
  on)
    hours="${2:-3}"
    [[ "$hours" =~ ^[0-9]+$ ]] && ((hours >= 1 && hours <= 24)) || { echo "Choose 1 to 24 hours."; exit 1; }
    way=public
    [[ "${3:-}" == random ]] && way=tunnel
    host="$(sed -n 's/^PUBLIC_HOST=//p' .env)"
    [[ "$way" == tunnel || -n "$host" ]] || { echo "Set PUBLIC_HOST in .env, or use: share.sh on $hours random"; exit 1; }

    stop_timer
    docker compose --profile share rm --stop --force guests >/dev/null 2>&1
    mkdir -p guest-data
    export SHARE_SECONDS=$((hours * 3600))
    docker compose --profile share up -d --no-build guests "$way" >/dev/null 2>&1

    address=""
    for _ in {1..40}; do
      address="$(find_address "$way" || true)"
      [[ -n "$address" ]] && break
      sleep 1
    done
    if [[ -z "$address" ]]; then
      off
      echo "The public address didn't come up. Sharing is off."
      exit 1
    fi

    # The guest app stops by itself too; this also takes the public address away.
    setsid nohup bash -c "sleep $SHARE_SECONDS; rm -f .share-timer; ./share.sh off" >/dev/null 2>&1 </dev/null &
    echo $! > .share-timer
    echo "$address until $(date -d "+$hours hours" '+%H:%M %Z')" > .share-until
    echo "Sharing is ON: $(cat .share-until)"
    ;;
  off)
    off
    echo "Sharing is OFF."
    ;;
  status)
    if [[ -n "$(docker compose --profile share ps -q guests)" && -f .share-until ]]; then
      echo "Sharing is ON: $(cat .share-until)"
    else
      echo "Sharing is OFF."
    fi
    ;;
  *)
    echo "Use: share.sh on [hours] [random] | off | status"
    exit 1
    ;;
esac
