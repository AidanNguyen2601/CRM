#!/usr/bin/env bash
# Kiểm tra SchemaUpgrader khớp với mô hình EF:
#   1. dựng SQL Server tạm (docker), khôi phục bản sao lưu CRM_DB thành CRM_Up
#   2. chạy ứng dụng trên CRM_Up (SchemaUpgrader nâng cấp DB cũ) và trên CRM_Fresh (EF tạo DB mới)
#   3. so cột / index / khoá ngoại của mọi bảng giữa hai DB, rồi dọn dẹp
# Cách dùng (Git Bash):  tools/schema-check.sh D:/Backups/CRM/CRM_DB_auto_xxx.bak
# Không đụng tới DB thật: chỉ đọc file .bak và dùng container / cổng riêng.
set -euo pipefail
BAK="${1:?Đường dẫn file .bak}"
NAME=crm-schema-check; PORT=14334; PW='Schema_Check_12345!'
ROOT="$(cd "$(dirname "$0")/.." && pwd)"; WEB="$ROOT/src/CRM.Web"
OUT="$(mktemp -d)"; PIDS=()
cleanup() { for p in "${PIDS[@]:-}"; do kill "$p" 2>/dev/null || true; done; docker rm -f "$NAME" >/dev/null 2>&1 || true; }
trap cleanup EXIT
sql() { MSYS_NO_PATHCONV=1 docker exec "$NAME" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$PW" -W -h -1 -s '|' "$@"; }

echo "== Dựng SQL Server tạm ($NAME:$PORT)"
docker rm -f "$NAME" >/dev/null 2>&1 || true
docker run -d --name "$NAME" -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$PW" -p "$PORT:1433" mcr.microsoft.com/mssql/server:2022-latest >/dev/null
for i in $(seq 1 30); do sql -Q "SELECT 1" >/dev/null 2>&1 && break; sleep 2; done
docker cp "$BAK" "$NAME:/tmp/b.bak"
FILES=$(sql -Q "SET NOCOUNT ON; RESTORE FILELISTONLY FROM DISK='/tmp/b.bak'" | awk -F'|' 'NF>2 {print $1}')
MOVES=""; n=0; for f in $FILES; do MOVES="$MOVES, MOVE '$f' TO '/var/opt/mssql/data/up_$n'"; n=$((n+1)); done
sql -Q "RESTORE DATABASE CRM_Up FROM DISK='/tmp/b.bak' WITH ${MOVES#, }" >/dev/null

echo "== Build và chạy ứng dụng trên CRM_Up (nâng cấp) và CRM_Fresh (tạo mới)"
dotnet build "$WEB" -nologo -v q >/dev/null
for pair in CRM_Up:5297 CRM_Fresh:5298; do
  db=${pair%%:*}; port=${pair##*:}
  ConnectionStrings__CrmConnection="Server=localhost,$PORT;Database=$db;User Id=sa;Password=$PW;TrustServerCertificate=True;MultipleActiveResultSets=true" \
  ASPNETCORE_URLS="http://localhost:$port" ASPNETCORE_ENVIRONMENT=Development \
    dotnet run --project "$WEB" --no-build --no-launch-profile > "$OUT/$db.log" 2>&1 &
  PIDS+=($!)
done
for port in 5297 5298; do
  for i in $(seq 1 90); do curl -sf "http://localhost:$port/health" >/dev/null && break; sleep 2; done
  curl -sf "http://localhost:$port/health" >/dev/null || { echo "Ứng dụng cổng $port không khởi động – xem log:"; tail -30 "$OUT"/*.log; exit 1; }
done

Q="SET NOCOUNT ON;
SELECT 'C',TABLE_NAME,COLUMN_NAME,DATA_TYPE,CHARACTER_MAXIMUM_LENGTH,NUMERIC_PRECISION,NUMERIC_SCALE,IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME IN (SELECT name FROM sys.tables) ORDER BY 2,3;
SELECT 'I',t.name,i.name,i.is_unique,STRING_AGG(c.name,',') WITHIN GROUP (ORDER BY ic.key_ordinal),i.has_filter FROM sys.indexes i JOIN sys.tables t ON t.object_id=i.object_id JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id GROUP BY t.name,i.name,i.is_unique,i.has_filter ORDER BY 2,3;
SELECT 'F',f.name,OBJECT_NAME(f.parent_object_id),OBJECT_NAME(f.referenced_object_id) FROM sys.foreign_keys f ORDER BY 2;"
sql -d CRM_Up -Q "$Q" > "$OUT/up.txt"
sql -d CRM_Fresh -Q "$Q" > "$OUT/fresh.txt"
if diff "$OUT/up.txt" "$OUT/fresh.txt" > "$OUT/diff.txt"; then
  echo "== KHỚP: $(wc -l < "$OUT/up.txt") dòng cấu trúc giống nhau giữa DB nâng cấp và DB tạo mới"
else
  echo "== KHÁC NHAU (< nâng cấp, > tạo mới):"; cat "$OUT/diff.txt"; exit 2
fi
