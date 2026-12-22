#!/bin/bash
# Funkce pro zobrazení nápovědy
usage() {
  echo "Usage: DB_PASSWORD=<password> $0 -d DB_NAME -u DB_USER [-c CONTAINER_NAME]"
  echo "The password is read from the DB_PASSWORD environment variable; when it is not set, the script asks for it."
  exit 1
}

# Defaultní hodnota pro CONTAINER_NAME
CONTAINER_NAME="MssqlDb"
OUTPUT_FILE="data.csv"
# Zpracování parametrů
while getopts ":c:d:u:" opt; do
  case $opt in
    c) CONTAINER_NAME="$OPTARG"
    ;;
    d) DB_NAME="$OPTARG"
    ;;
    u) DB_USER="$OPTARG"
    ;;
    \?) echo "Invalid option -$OPTARG" >&2
        usage
    ;;
    :) echo "Option -$OPTARG requires an argument." >&2
       usage
    ;;
  esac
done

# The password never goes on a command line, where other users of the machine could read it
if [ -z "$DB_PASSWORD" ]; then
  read -r -s -p "Database password: " DB_PASSWORD
  echo
fi

# Kontrola, zda byly zadány povinné parametry
if [ -z "$DB_NAME" ] || [ -z "$DB_USER" ] || [ -z "$DB_PASSWORD" ]; then
  echo "Error: Missing required parameters."
  usage
fi

# SQL dotaz pro výběr dat
SQL_QUERY="SELECT Id AS id, Password AS password, PrivateKeyFile AS private_key, PrivateKeyPassword AS private_key_password, ' ' AS private_key_certificate FROM ClusterAuthenticationCredentials WHERE IsDeleted = 0"

# Výběr dat a vytvoření CSV souboru uvnitř kontejneru
# sqlcmd reads the password from the SQLCMDPASSWORD environment variable of the container
export SQLCMDPASSWORD="$DB_PASSWORD"
(umask 077; docker exec -i -e SQLCMDPASSWORD "$CONTAINER_NAME" /opt/mssql-tools/bin/sqlcmd -d "$DB_NAME" -U "$DB_USER" -Q "$SQL_QUERY" -s"," -W > "$OUTPUT_FILE")

# Odstranění nadbytečných řádků a náhrada NULL za mezeru
sed -i '/^id,password,private_key,private_key_password$/d' $OUTPUT_FILE
sed -i '/^--/d' $OUTPUT_FILE
sed -i '/^$/d' $OUTPUT_FILE
sed -i 's/NULL/ /g' $OUTPUT_FILE
sed -i '/rows affected/d' $OUTPUT_FILE

echo "CSV file has been created successfully: $OUTPUT_FILE"
