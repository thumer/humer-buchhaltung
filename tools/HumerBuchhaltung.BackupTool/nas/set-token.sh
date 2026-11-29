#!/bin/sh
# Stores the backup token in the file "token" next to this script.
# It is not shown while typing and does not end up in the shell history.
cd "$(dirname "$0")" || exit 1
printf 'Zugangsschluessel der Sicherung (beginnt mit hbk_), dann Enter: '
stty -echo
read -r TOKEN
stty echo
echo
case "$TOKEN" in
  hbk_*) ;;
  *) echo 'Das ist kein Zugangsschluessel der Sicherung. Nichts gespeichert.'; exit 1 ;;
esac
umask 077
printf '%s' "$TOKEN" > token
chmod 600 token
echo 'Gespeichert.'
