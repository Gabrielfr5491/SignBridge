#!/bin/sh
set -eu

API_URL="${SIGNBRIDGE_PUBLIC_API_URL:-}"
ESCAPED_URL="$(printf '%s' "$API_URL" | sed 's/\\/\\\\/g; s/"/\\"/g')"

cat > /usr/share/nginx/html/config.js <<EOF
window.__SIGNBRIDGE_CONFIG__ = {
  apiBaseUrl: "${ESCAPED_URL}"
};
EOF

exec nginx -g "daemon off;"

