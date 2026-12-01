#!/usr/bin/env bash
set -euo pipefail

export ELASTICSEARCH_URL="http://127.0.0.1:9200"

ES_JAVA_OPTS="-Xms512m -Xmx512m" \
  /usr/share/elasticsearch/bin/elasticsearch \
  -Ediscovery.type=single-node \
  -Expack.security.enabled=false \
  -Eaction.destructive_requires_name=false \
  -Enode.store.allow_mmap=false \
  -Enetwork.host=127.0.0.1 \
  >/tmp/elasticsearch.log 2>&1 &
es_pid=$!

cleanup() {
  kill "$es_pid" 2>/dev/null || true
  wait "$es_pid" 2>/dev/null || true
}
trap cleanup EXIT

ready=false
for attempt in $(seq 1 90); do
  if curl --max-time 2 --fail --silent "$ELASTICSEARCH_URL/_cluster/health" >/dev/null; then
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
mkdir -p /tmp/dotnet-sdk-10
printf '{"sdk":{"version":"10.0.100","rollForward":"disable"},"test":{"runner":"Microsoft.Testing.Platform"}}\n' > /tmp/dotnet-sdk-10/global.json
cd /tmp/dotnet-sdk-10
dotnet test --project /workspace/tests/Foundatio.Repositories.Elasticsearch.Tests/Foundatio.Repositories.Elasticsearch.Tests.csproj \
  --no-restore \
  -p:ReferenceFoundatioSource=false \
  -p:ReferenceFoundatioRepositoriesSource=false \
  --filter-method '*GetByIdAsync_DoesNotRepopulateStaleDocumentAfterPatchInvalidatesCache*' \
  --output Detailed

dotnet test --project /workspace/tests/Foundatio.Repositories.Elasticsearch.Tests/Foundatio.Repositories.Elasticsearch.Tests.csproj \
  --no-restore \
  -p:ReferenceFoundatioSource=false \
  -p:ReferenceFoundatioRepositoriesSource=false \
  --filter-method '*SaveAsync_DoesNotRepopulateAnOlderDocumentAfterAConcurrentSave*' \
  --output Detailed
