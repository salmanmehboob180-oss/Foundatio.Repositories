#!/usr/bin/env bash
set -euo pipefail

export ELASTICSEARCH_URL="http://127.0.0.1:9200"

runuser -u elasticsearch -- env ES_JAVA_OPTS="-Xms512m -Xmx512m" \
  /usr/share/elasticsearch/bin/elasticsearch \
  -Ediscovery.type=single-node \
  -Expack.security.enabled=false \
  -Eaction.destructive_requires_name=false \
  -Enode.store.allow_mmap=false \
  -Enetwork.host=127.0.0.1 \
  >/tmp/elasticsearch.log 2>&1 &
es_launcher_pid=$!

cleanup() {
  kill "$es_launcher_pid" 2>/dev/null || true
  pkill -u elasticsearch 2>/dev/null || true
}
trap cleanup EXIT

ready=false
for attempt in $(seq 1 90); do
  if curl --fail --silent "$ELASTICSEARCH_URL/_cluster/health" >/dev/null; then
    ready=true
    break
  fi
  sleep 2
done

if [ "$ready" != true ]; then
  echo "Elasticsearch failed to become ready; log follows:"
  cat /tmp/elasticsearch.log
  exit 1
fi

echo "Elasticsearch is healthy as a local process in the verifier container."
echo "Running the baseline regression using restored NuGet packages only."
dotnet test /workspace/tests/Foundatio.Repositories.Elasticsearch.Tests/Foundatio.Repositories.Elasticsearch.Tests.csproj \
  --no-restore \
  -p:ReferenceFoundatioSource=false \
  -p:ReferenceFoundatioRepositoriesSource=false \
  --filter "FullyQualifiedName~GetByIdAsync_DoesNotRepopulateStaleDocumentAfterPatchInvalidatesCache" \
  --logger "console;verbosity=detailed"
