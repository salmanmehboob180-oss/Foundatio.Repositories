FROM docker.elastic.co/elasticsearch/elasticsearch:9.4.0 AS elasticsearch

FROM mcr.microsoft.com/dotnet/sdk:10.0.100

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl util-linux ca-certificates \
    && rm -rf /var/lib/apt/lists/* \
    && groupadd --system elasticsearch \
    && useradd --system --gid elasticsearch --create-home --home-dir /home/elasticsearch --shell /usr/sbin/nologin elasticsearch \
    && mkdir -p /workspace \
    && chown elasticsearch:elasticsearch /workspace

COPY --from=elasticsearch --chown=elasticsearch:elasticsearch /usr/share/elasticsearch /usr/share/elasticsearch

WORKDIR /workspace
COPY --chown=elasticsearch:elasticsearch . .

ENV NUGET_PACKAGES=/home/elasticsearch/.nuget/packages
USER elasticsearch

RUN dotnet --version \
    && dotnet restore tests/Foundatio.Repositories.Elasticsearch.Tests/Foundatio.Repositories.Elasticsearch.Tests.csproj \
       -p:WarningsNotAsErrors=NU1902 \
       -p:ReferenceFoundatioSource=false \
       -p:ReferenceFoundatioRepositoriesSource=false

COPY --chown=elasticsearch:elasticsearch .github/issue-323-local/run-local.sh /usr/local/bin/run-local.sh
RUN chmod 0755 /usr/local/bin/run-local.sh

ENTRYPOINT ["/usr/local/bin/run-local.sh"]
