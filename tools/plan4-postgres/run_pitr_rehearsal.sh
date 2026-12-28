#!/bin/bash
# بروفة PITR مهمة 66 على العنقود الوهمي: base backup بحساب
# النسخ (REPLICATION على حساب الدخول نفسه) + WAL مؤرشف +
# استعادة لنقطة بين كتابتين؛ علامة قبل الهدف حاضرة وبعده غائبة.
set -e
export PATH=/usr/lib/postgresql/16/bin:$PATH
ROOT=${PG61_ROOT:-/tmp/pg61}
# حساب النسخ يحتاج REPLICATION على حساب الدخول نفسه (لا تُورث)
psql -h $ROOT -p 55441 -U postgres -d postgres -qc "ALTER ROLE backup_login REPLICATION"
grep -q replication $ROOT/data/pg_hba.conf || echo "hostssl replication backup_login 127.0.0.1/32 scram-sha-256" >> $ROOT/data/pg_hba.conf
psql -h $ROOT -p 55441 -U postgres -d postgres -qc "SELECT pg_reload_conf()" >/dev/null
rm -rf $ROOT/base $ROOT/pitr
START=$(date +%s.%N)
PGPASSWORD=dummy-backup-pw PGSSLMODE=verify-full PGSSLROOTCERT=$ROOT/ca.crt \
  pg_basebackup -h localhost -p 55441 -U backup_login -D $ROOT/base -Ft -z -Xs --checkpoint=fast
echo "basebackup done: $(ls $ROOT/base)"
# كتابة أ ثم نقطة الهدف ثم كتابة ب
PGPASSWORD=dummy-device-a-pw psql -h localhost -p 55441 -U device_a -d triplea_dummy -v ON_ERROR_STOP=1 -qc \
 "INSERT INTO triplea.\"Clients\" (\"Id\",\"Name\",\"Balance\",\"IsActive\",\"CreatedAtUtc\",\"RowVersion\") VALUES (40,'علامة قبل الهدف',1,true,now(),1)"
psql -h $ROOT -p 55441 -U postgres -d triplea_dummy -qc "SELECT pg_switch_wal()" >/dev/null
sleep 2
TARGET=$(psql -h $ROOT -p 55441 -U postgres -d triplea_dummy -Atc "SELECT to_char(clock_timestamp() AT TIME ZONE 'UTC','YYYY-MM-DD HH24:MI:SS.US+00')")
sleep 1
PGPASSWORD=dummy-device-a-pw psql -h localhost -p 55441 -U device_a -d triplea_dummy -v ON_ERROR_STOP=1 -qc \
 "INSERT INTO triplea.\"Clients\" (\"Id\",\"Name\",\"Balance\",\"IsActive\",\"CreatedAtUtc\",\"RowVersion\") VALUES (41,'علامة بعد الهدف',2,true,now(),1)"
psql -h $ROOT -p 55441 -U postgres -d triplea_dummy -qc "SELECT pg_switch_wal()" >/dev/null
sleep 2
echo "target=$TARGET wal_archive=$(ls $ROOT/wal | wc -l) files"
# استعادة PITR في مجلد جديد
mkdir -p $ROOT/pitr
tar -xzf $ROOT/base/base.tar.gz -C $ROOT/pitr
[ -f $ROOT/base/pg_wal.tar.gz ] && mkdir -p $ROOT/pitr/pg_wal && tar -xzf $ROOT/base/pg_wal.tar.gz -C $ROOT/pitr/pg_wal || true
cat >> $ROOT/pitr/postgresql.auto.conf <<EOF
port = 55442
listen_addresses = '127.0.0.1'
unix_socket_directories = '$ROOT'
ssl = off
archive_mode = off
restore_command = 'cp $ROOT/wal/%f %p'
recovery_target_time = '$TARGET'
recovery_target_action = 'promote'
recovery_target_inclusive = true
EOF
# pg_hba المستعاد: مقبس محلي trust للفحص
printf "local all postgres trust\nhostssl all all 127.0.0.1/32 scram-sha-256\n" > $ROOT/pitr/pg_hba.conf
touch $ROOT/pitr/recovery.signal
chown -R postgres:postgres $ROOT/base $ROOT/pitr; chmod 700 $ROOT/pitr
RSTART=$(date +%s.%N)
su postgres -c "/usr/lib/postgresql/16/bin/pg_ctl -D $ROOT/pitr -l $ROOT/pitr.log -w -t 60 start"
REND=$(date +%s.%N)
A=$(psql -h $ROOT -p 55442 -U postgres -d triplea_dummy -Atc "SELECT count(*) FROM triplea.\"Clients\" WHERE \"Id\"=40")
B=$(psql -h $ROOT -p 55442 -U postgres -d triplea_dummy -Atc "SELECT count(*) FROM triplea.\"Clients\" WHERE \"Id\"=41")
TOTAL=$(psql -h $ROOT -p 55442 -U postgres -d triplea_dummy -Atc "SELECT count(*) FROM triplea.\"Clients\"")
echo "PITR marker_before=$A marker_after=$B total_clients=$TOTAL"
python3 -c "print(f'RTO_restore_seconds={$REND-$RSTART:.1f}')"
su postgres -c "/usr/lib/postgresql/16/bin/pg_ctl -D $ROOT/pitr -m fast stop" >/dev/null
[ "$A" = "1" ] && [ "$B" = "0" ] && echo "PITR_PASS" || echo "PITR_FAIL"
