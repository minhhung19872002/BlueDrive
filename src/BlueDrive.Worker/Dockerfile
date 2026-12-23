# Build context: repository root. docker build -f src/BlueDrive.Worker/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props BlueDrive.slnx ./
COPY src/BlueDrive.Domain/BlueDrive.Domain.csproj src/BlueDrive.Domain/
COPY src/BlueDrive.Application/BlueDrive.Application.csproj src/BlueDrive.Application/
COPY src/BlueDrive.Infrastructure/BlueDrive.Infrastructure.csproj src/BlueDrive.Infrastructure/
COPY src/BlueDrive.Worker/BlueDrive.Worker.csproj src/BlueDrive.Worker/
RUN dotnet restore src/BlueDrive.Worker/BlueDrive.Worker.csproj
COPY src/ src/
ARG GIT_SHA=dev
RUN dotnet publish src/BlueDrive.Worker/BlueDrive.Worker.csproj -c Release -o /app --no-restore /p:UseAppHost=false /p:GIT_SHA=${GIT_SHA} \
    && cd /app/runtimes && rm -rf win* osx* android* ios*

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# ffmpeg/ffprobe: video & audio thumbnails/metadata; poppler-utils: pdftoppm; tesseract: text in pictures and scans; postgresql-client: pg_dump/pg_restore for backups.
# upgrade: security fixes released after the base image was built (Trivy blocks High/Critical, HSMT 3.4).
RUN apt-get update \
    && apt-get upgrade -y --no-install-recommends \
    && apt-get install -y --no-install-recommends ffmpeg poppler-utils tesseract-ocr tesseract-ocr-vie postgresql-client fonts-noto-core libfontconfig1 curl \
    && rm -rf /var/lib/apt/lists/*
# What pictures show (OD-142): the picture half of SigLIP 2, Apache-2.0, 55 MB. The pictures stay on the server.
ADD --chmod=644 --checksum=sha256:a0740d409b91ba59c273efa530b238efcf603fd968c7940bf313f071a5de27ed \
    https://huggingface.co/onnx-community/siglip2-base-patch16-224-ONNX/resolve/dedd1e35000301332db9d8d769b3c0f9d5af72ad/onnx/vision_model_q4f16.onnx \
    /models/siglip2-base-patch16-224-vision-q4f16.onnx
WORKDIR /app
COPY --from=build /app .
ARG GIT_SHA=dev
ENV DOTNET_gcServer=0 \
    GIT_SHA=${GIT_SHA} \
    PictureLabels__Model=/models/siglip2-base-patch16-224-vision-q4f16.onnx \
    TZ=Asia/Ho_Chi_Minh
ENTRYPOINT ["dotnet", "BlueDrive.Worker.dll"]
