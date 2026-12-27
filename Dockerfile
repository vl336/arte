FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files and restore dependencies
COPY PictureOfTheDay.sln ./
COPY src/PictureOfTheDay.Core/PictureOfTheDay.Core.csproj src/PictureOfTheDay.Core/
COPY src/PictureOfTheDay.ContentValidator/PictureOfTheDay.ContentValidator.csproj src/PictureOfTheDay.ContentValidator/
COPY src/PictureOfTheDay.Bot/PictureOfTheDay.Bot.csproj src/PictureOfTheDay.Bot/
RUN dotnet restore src/PictureOfTheDay.Bot/PictureOfTheDay.Bot.csproj && \
    dotnet restore src/PictureOfTheDay.ContentValidator/PictureOfTheDay.ContentValidator.csproj

# Copy source code and dataset
COPY src/ src/
COPY dataset/ dataset/

# Validate datasets (artwork datasets and thematic period datasets), quiz constraints, and image file presence
RUN dotnet run --no-restore --configuration Release \
    --project src/PictureOfTheDay.ContentValidator/PictureOfTheDay.ContentValidator.csproj \
    -- dataset/paintings dataset/test_theme dataset/italian_renaissance_week

# Publish bot application
RUN dotnet publish src/PictureOfTheDay.Bot/PictureOfTheDay.Bot.csproj \
    --no-restore -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish ./
COPY --from=build /src/dataset ./dataset

USER $APP_UID

ENTRYPOINT ["dotnet", "PictureOfTheDay.Bot.dll"]
