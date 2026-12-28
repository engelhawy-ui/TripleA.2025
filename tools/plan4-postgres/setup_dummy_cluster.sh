#!/bin/bash
# عنقود PostgreSQL 16 وهمي معزول لبروفة 61-67: SSL بشهادة
# ذاتية SAN=localhost، scram على TCP، أرشفة WAL، كلمات سر
# وهمية للبروفة فقط، يُحذف مجلده كله بعد الانتهاء.
# تشغيل: PG61_ROOT=/tmp/pg61 bash setup_dummy_cluster.sh
set -e
export PATH=/usr/lib/postgresql/16/bin:$PATH
ROOT=${PG61_ROOT:-/tmp/pg61}
HERE=$(cd "$(dirname "$0")" && pwd)
rm -rf $ROOT; mkdir -p $ROOT/data $ROOT/wal $ROOT/work
openssl req -x509 -newkey rsa:2048 -keyout $ROOT/server.key -out $ROOT/server.crt -days 3 -nodes -subj "/CN=localhost" -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" 2>/dev/null
cp $ROOT/server.crt $ROOT/ca.crt
chmod 600 $ROOT/server.key; chmod 644 $ROOT/server.crt $ROOT/ca.crt
chown -R postgres:postgres $ROOT
su postgres -c "/usr/lib/postgresql/16/bin/initdb -D $ROOT/data -U postgres --auth-local=trust --auth-host=scram-sha-256 --encoding=UTF8 --wal-segsize=1" >/dev/null
cat >> $ROOT/data/postgresql.conf <<EOF
port = 55441
listen_addresses = '127.0.0.1'
unix_socket_directories = '$ROOT'
ssl = on
ssl_cert_file = '$ROOT/server.crt'
ssl_key_file = '$ROOT/server.key'
wal_level = replica
archive_mode = on
archive_command = 'test ! -f $ROOT/wal/%f && cp %p $ROOT/wal/%f'
archive_timeout = 60s
max_wal_senders = 4
EOF
cat > $ROOT/data/pg_hba.conf <<EOF
local all postgres trust
hostssl all all 127.0.0.1/32 scram-sha-256
hostnossl all all 127.0.0.1/32 reject
EOF
chown postgres:postgres $ROOT/data/postgresql.conf $ROOT/data/pg_hba.conf
su postgres -c "/usr/lib/postgresql/16/bin/pg_ctl -D $ROOT/data -l $ROOT/server.log -w start"
psql -h $ROOT -p 55441 -U postgres -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE triplea_dummy"
psql -h $ROOT -p 55441 -U postgres -d triplea_dummy -v ON_ERROR_STOP=1 -q -f "$HERE/62_roles_triggers_audit.sql"
psql -h $ROOT -p 55441 -U postgres -d triplea_dummy -v ON_ERROR_STOP=1 <<'SQL'
CREATE ROLE migrator_login LOGIN PASSWORD 'dummy-migrator-pw';
CREATE ROLE device_a LOGIN PASSWORD 'dummy-device-a-pw';
CREATE ROLE device_b LOGIN PASSWORD 'dummy-device-b-pw';
CREATE ROLE report_ro LOGIN PASSWORD 'dummy-report-pw';
CREATE ROLE auditor_login LOGIN PASSWORD 'dummy-auditor-pw';
CREATE ROLE backup_login LOGIN PASSWORD 'dummy-backup-pw';
GRANT triplea_migrator TO migrator_login;
GRANT triplea_app_rw TO device_a, device_b;
GRANT triplea_app_ro TO report_ro;
GRANT triplea_auditor TO auditor_login;
GRANT triplea_backup TO backup_login;
SQL
echo CLUSTER_READY
psql -h $ROOT -p 55441 -U postgres -d triplea_dummy -Atc "select version(); show ssl; show archive_mode"
