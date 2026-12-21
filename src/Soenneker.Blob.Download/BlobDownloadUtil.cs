using Soenneker.Utils.File.Abstract;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Soenneker.Blob.Client.Abstract;
using Soenneker.Blob.Download.Abstract;
using Soenneker.Extensions.Stream;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using Soenneker.Utils.MemoryStream.Abstract;
using Soenneker.Utils.Path.Abstract;

namespace Soenneker.Blob.Download;

/// <inheritdoc cref="IBlobDownloadUtil"/>
public sealed class BlobDownloadUtil : IBlobDownloadUtil
{
    private static readonly Action<ILogger, string, Exception?> _logCleanupFailed =
        LoggerMessage.Define<string>(LogLevel.Warning, default, "Could not remove incomplete blob download at {location}", new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string, string, Exception?> _logDownloadedFile =
        LoggerMessage.Define<string, string>(LogLevel.Debug, default, "Finished download from {relativeUrl}, stored at {location}", new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string, Exception?> _logDownloadedStream =
        LoggerMessage.Define<string>(LogLevel.Debug, default, "Finished download from {relativeUrl} into MemoryStream", new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string, Exception?> _logDownloading =
        LoggerMessage.Define<string>(LogLevel.Debug, default, "Beginning download of blob {blob}", new LogDefineOptions { SkipEnabledCheck = true });

    private readonly ILogger<BlobDownloadUtil> _logger;
    private readonly IBlobClientUtil _blobClientUtil;
    private readonly IMemoryStreamUtil _memoryStreamUtil;
    private readonly IPathUtil _pathUtil;

    private readonly IFileUtil _fileUtil;

    public BlobDownloadUtil(IBlobClientUtil blobClientUtil, ILogger<BlobDownloadUtil> logger, IMemoryStreamUtil memoryStreamUtil, IPathUtil pathUtil, IFileUtil fileUtil)
    {
        _fileUtil = fileUtil;
        _blobClientUtil = blobClientUtil;
        _logger = logger;
        _memoryStreamUtil = memoryStreamUtil;
        _pathUtil = pathUtil;
    }

    public async ValueTask<FileInfo> Download(string container, string relativeUrl, PublicAccessType publicAccessType = PublicAccessType.None, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        BlobClient blobClient = await GetClient(container, relativeUrl, publicAccessType, cancellationToken).NoSync();

        string downloadPath = await _pathUtil.GetRandomTempFilePath(".tmp", cancellationToken).NoSync();

        try
        {
            await blobClient.DownloadToAsync(downloadPath, cancellationToken).NoSync();
        }
        catch
        {
            try
            {
                await _fileUtil.Delete(downloadPath, cancellationToken: CancellationToken.None).NoSync();
            }
            catch (Exception exception)
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                    _logCleanupFailed(_logger, downloadPath, exception);
            }

            throw;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
            _logDownloadedFile(_logger, relativeUrl, downloadPath, null);

        return new FileInfo(downloadPath);
    }

    public async ValueTask<MemoryStream> DownloadToMemory(string container, string relativeUrl, PublicAccessType publicAccessType = PublicAccessType.None, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        BlobClient blobClient = await GetClient(container, relativeUrl, publicAccessType, cancellationToken).NoSync();

        MemoryStream memoryStream = await _memoryStreamUtil.Get(cancellationToken).NoSync();

        try
        {
            _ = await blobClient.DownloadToAsync(memoryStream, cancellationToken).NoSync();
        }
        catch
        {
            await memoryStream.DisposeAsync().NoSync();
            throw;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
            _logDownloadedStream(_logger, relativeUrl, null);

        memoryStream.ToStart();

        return memoryStream;
    }

    public async ValueTask<string> DownloadToString(string container, string relativeUrl, PublicAccessType publicAccessType = PublicAccessType.None, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using MemoryStream memoryStream = await DownloadToMemory(container, relativeUrl, publicAccessType, cancellationToken).NoSync();

        return await memoryStream.ToStr(cancellationToken: cancellationToken).NoSync();
    }

    private async ValueTask<BlobClient> GetClient(string container, string relativeUrl, PublicAccessType publicAccessType, CancellationToken cancellationToken)
    {
        BlobClient blobClient = await _blobClientUtil.Get(container, relativeUrl, publicAccessType, cancellationToken).NoSync();

        if (_logger.IsEnabled(LogLevel.Debug))
            _logDownloading(_logger, blobClient.Uri.GetLeftPart(UriPartial.Path), null);

        return blobClient;
    }
}
