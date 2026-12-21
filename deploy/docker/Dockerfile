# Build context = repository root (see deploy/docker-compose.yml).

FROM node:22-alpine AS web
WORKDIR /web
COPY src/Web/erpcore-web/package*.json ./
RUN npm ci
COPY src/Web/erpcore-web/ ./
# Baked into the bundle and returned by /api/build; the SPA reloads when the two differ. Declared after the install so a
# new build id does not re-run npm ci.
ARG APP_BUILD_ID=dev
ENV APP_BUILD_ID=$APP_BUILD_ID
# Screenshot builds only (scripts/local-up.sh docs): offers the hidden uk and pl UI. Left at 0 by every release build.
ARG OFFER_ALL_LOCALES=0
ENV OFFER_ALL_LOCALES=$OFFER_ALL_LOCALES
RUN npm run build

# Pinned to the SDK in global.json: analyzer sets change between feature bands and warnings are errors here.
FROM mcr.microsoft.com/dotnet/sdk:10.0.400 AS build
WORKDIR /src
# .editorconfig decides which analyzer rules apply; without it the build analyses generated code differently than local/CI.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
# One COPY per project so the restore layer is cached. Add a line here when a module or host project is added.
COPY src/Host/ErpCore.Api/ErpCore.Api.csproj src/Host/ErpCore.Api/
COPY src/Host/ErpCore.ServiceDefaults/ErpCore.ServiceDefaults.csproj src/Host/ErpCore.ServiceDefaults/
COPY src/Kernel/ErpCore.Contracts/ErpCore.Contracts.csproj src/Kernel/ErpCore.Contracts/
COPY src/Kernel/ErpCore.Infrastructure/ErpCore.Infrastructure.csproj src/Kernel/ErpCore.Infrastructure/
COPY src/Kernel/ErpCore.SharedKernel/ErpCore.SharedKernel.csproj src/Kernel/ErpCore.SharedKernel/
COPY src/Modules/Ai/ErpCore.Modules.Ai.Contracts/ErpCore.Modules.Ai.Contracts.csproj src/Modules/Ai/ErpCore.Modules.Ai.Contracts/
COPY src/Modules/Ai/ErpCore.Modules.Ai/ErpCore.Modules.Ai.csproj src/Modules/Ai/ErpCore.Modules.Ai/
COPY src/Modules/Audit/ErpCore.Modules.Audit.Contracts/ErpCore.Modules.Audit.Contracts.csproj src/Modules/Audit/ErpCore.Modules.Audit.Contracts/
COPY src/Modules/Audit/ErpCore.Modules.Audit/ErpCore.Modules.Audit.csproj src/Modules/Audit/ErpCore.Modules.Audit/
COPY src/Modules/Catalog/ErpCore.Modules.Catalog.Contracts/ErpCore.Modules.Catalog.Contracts.csproj src/Modules/Catalog/ErpCore.Modules.Catalog.Contracts/
COPY src/Modules/Catalog/ErpCore.Modules.Catalog/ErpCore.Modules.Catalog.csproj src/Modules/Catalog/ErpCore.Modules.Catalog/
COPY src/Modules/Identity/ErpCore.Modules.Identity.Contracts/ErpCore.Modules.Identity.Contracts.csproj src/Modules/Identity/ErpCore.Modules.Identity.Contracts/
COPY src/Modules/Identity/ErpCore.Modules.Identity/ErpCore.Modules.Identity.csproj src/Modules/Identity/ErpCore.Modules.Identity/
COPY src/Modules/Importing/ErpCore.Modules.Importing.Contracts/ErpCore.Modules.Importing.Contracts.csproj src/Modules/Importing/ErpCore.Modules.Importing.Contracts/
COPY src/Modules/Importing/ErpCore.Modules.Importing/ErpCore.Modules.Importing.csproj src/Modules/Importing/ErpCore.Modules.Importing/
COPY src/Modules/Integration/ErpCore.Modules.Integration.Contracts/ErpCore.Modules.Integration.Contracts.csproj src/Modules/Integration/ErpCore.Modules.Integration.Contracts/
COPY src/Modules/Integration/ErpCore.Modules.Integration/ErpCore.Modules.Integration.csproj src/Modules/Integration/ErpCore.Modules.Integration/
COPY src/Modules/Inventory/ErpCore.Modules.Inventory.Contracts/ErpCore.Modules.Inventory.Contracts.csproj src/Modules/Inventory/ErpCore.Modules.Inventory.Contracts/
COPY src/Modules/Inventory/ErpCore.Modules.Inventory/ErpCore.Modules.Inventory.csproj src/Modules/Inventory/ErpCore.Modules.Inventory/
COPY src/Modules/Ledger/ErpCore.Modules.Ledger.Contracts/ErpCore.Modules.Ledger.Contracts.csproj src/Modules/Ledger/ErpCore.Modules.Ledger.Contracts/
COPY src/Modules/Ledger/ErpCore.Modules.Ledger/ErpCore.Modules.Ledger.csproj src/Modules/Ledger/ErpCore.Modules.Ledger/
COPY src/Modules/Metadata/ErpCore.Modules.Metadata.Contracts/ErpCore.Modules.Metadata.Contracts.csproj src/Modules/Metadata/ErpCore.Modules.Metadata.Contracts/
COPY src/Modules/Metadata/ErpCore.Modules.Metadata/ErpCore.Modules.Metadata.csproj src/Modules/Metadata/ErpCore.Modules.Metadata/
COPY src/Modules/Numbering/ErpCore.Modules.Numbering.Contracts/ErpCore.Modules.Numbering.Contracts.csproj src/Modules/Numbering/ErpCore.Modules.Numbering.Contracts/
COPY src/Modules/Numbering/ErpCore.Modules.Numbering/ErpCore.Modules.Numbering.csproj src/Modules/Numbering/ErpCore.Modules.Numbering/
COPY src/Modules/Parties/ErpCore.Modules.Parties.Contracts/ErpCore.Modules.Parties.Contracts.csproj src/Modules/Parties/ErpCore.Modules.Parties.Contracts/
COPY src/Modules/Parties/ErpCore.Modules.Parties/ErpCore.Modules.Parties.csproj src/Modules/Parties/ErpCore.Modules.Parties/
COPY src/Modules/Rules/ErpCore.Modules.Rules.Contracts/ErpCore.Modules.Rules.Contracts.csproj src/Modules/Rules/ErpCore.Modules.Rules.Contracts/
COPY src/Modules/Rules/ErpCore.Modules.Rules/ErpCore.Modules.Rules.csproj src/Modules/Rules/ErpCore.Modules.Rules/
COPY src/Modules/Payments/ErpCore.Modules.Payments.Contracts/ErpCore.Modules.Payments.Contracts.csproj src/Modules/Payments/ErpCore.Modules.Payments.Contracts/
COPY src/Modules/Payments/ErpCore.Modules.Payments/ErpCore.Modules.Payments.csproj src/Modules/Payments/ErpCore.Modules.Payments/
COPY src/Modules/Reporting/ErpCore.Modules.Reporting.Contracts/ErpCore.Modules.Reporting.Contracts.csproj src/Modules/Reporting/ErpCore.Modules.Reporting.Contracts/
COPY src/Modules/Reporting/ErpCore.Modules.Reporting/ErpCore.Modules.Reporting.csproj src/Modules/Reporting/ErpCore.Modules.Reporting/
COPY src/Modules/Sales/ErpCore.Modules.Sales.Contracts/ErpCore.Modules.Sales.Contracts.csproj src/Modules/Sales/ErpCore.Modules.Sales.Contracts/
COPY src/Modules/Sales/ErpCore.Modules.Sales/ErpCore.Modules.Sales.csproj src/Modules/Sales/ErpCore.Modules.Sales/
COPY src/Modules/Studio/ErpCore.Modules.Studio.Contracts/ErpCore.Modules.Studio.Contracts.csproj src/Modules/Studio/ErpCore.Modules.Studio.Contracts/
COPY src/Modules/Studio/ErpCore.Modules.Studio/ErpCore.Modules.Studio.csproj src/Modules/Studio/ErpCore.Modules.Studio/
RUN dotnet restore src/Host/ErpCore.Api/ErpCore.Api.csproj
COPY src/ src/
COPY schemas/ schemas/
COPY templates/ templates/
# Pre-generate Wolverine handler code with the Production service graph; runtime uses TypeLoadMode.Static (see WolverineExtensions).
# Dummy settings: codegen write never starts the host, opens a connection or loads certificates.
RUN mkdir -p /tmp/no-plugins && cd src/Host/ErpCore.Api \
 && ASPNETCORE_ENVIRONMENT=Production \
    ConnectionStrings__erpcore="Host=codegen;Database=codegen" \
    ConnectionStrings__erpcore_migrations="Host=codegen;Database=codegen" \
    Plugins__Path=/tmp/no-plugins \
    dotnet run --no-launch-profile --no-restore -c Release -- codegen write
RUN dotnet publish src/Host/ErpCore.Api -c Release -o /app --no-restore
COPY --from=web /web/dist /app/wwwroot

# -extra: the chiseled image plus ICU and tzdata. The plain one runs with invariant globalization and no zone files, so an invitation's
# expiry could be written neither in Asia/Baku nor in az (Identity:Invitations:DefaultTimeZone is checked at startup).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS final
ARG APP_BUILD_ID=dev
WORKDIR /app
COPY --from=build /app .
# The binaries ship with their licences: ours and the third-party notices.
COPY LICENSE LICENSE-EXCEPTION.md THIRD-PARTY-NOTICES.md ./
USER app
ENV APP_BUILD_ID=$APP_BUILD_ID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet","ErpCore.Api.dll"]
