#!/bin/bash
set -euo pipefail
: "${SQLCMDPASSWORD:?Missing admin password}"
: "${APP_SQL_PASSWORD:?Missing app password}"
if [[ ! "$APP_SQL_PASSWORD" =~ ^[A-Za-z0-9_@!#%+.-]{16,80}$ ]]; then
  echo "App password must be 16-80 characters from the documented safe set." >&2
  exit 1
fi
sql() { /opt/mssql-tools18/bin/sqlcmd -S sqlserver -U sa -C -b -I "$@"; }
sql -i /bootstrap/01_schema.sql
sql -i /bootstrap/03_application_exports.sql
if [[ "$(sql -d JobPortalDb_3Layers -h -1 -W -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.Users;" | tr -d '\r[:space:]')" == '0' ]]; then
  sql -i /bootstrap/02_seed.sql
fi
sql -d JobPortalDb_3Layers <<SQL
IF SUSER_ID('jobportal_app') IS NULL CREATE LOGIN jobportal_app WITH PASSWORD = '${APP_SQL_PASSWORD}', CHECK_POLICY = ON;
ELSE ALTER LOGIN jobportal_app WITH PASSWORD = '${APP_SQL_PASSWORD}';
IF USER_ID('jobportal_app') IS NULL CREATE USER jobportal_app FOR LOGIN jobportal_app;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::dbo TO jobportal_app;
-- Replacing job-skill links is the only physical DELETE required by this workflow.
GRANT DELETE ON OBJECT::dbo.JobSkills TO jobportal_app;
GRANT DELETE ON OBJECT::dbo.ApplicantSkills TO jobportal_app;
SQL

