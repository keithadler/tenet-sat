set -eu
while read -r case id rest; do
    curl -fsSL --retry 2 --max-time 150 "https://benchmark-database.de/file/$id?context=cnf" -o "$case.xz"
    xz -t "$case.xz"
    echo "$case downloaded"
done < inputs.tsv
