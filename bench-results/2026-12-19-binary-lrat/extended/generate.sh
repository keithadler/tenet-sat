set -eu
name=$1
xz -dc "$name.xz" > "$name.cnf"
cadical --lrat "$name.cnf" "$name.bin" > "$name.log" || test $? -eq 20
test "$(tail -1 "$name.log")" = 'c exit 20'
ls -l "$name.bin"
