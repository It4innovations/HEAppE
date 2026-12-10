using HEAppE.ExtModels.FileTransfer.Models;
using System.IO;
using System.Threading.Tasks;

namespace HEAppE.ServiceTier.FileTransfer;

public interface IFileTransferService
{
    Task<FileTransferMethodExt> TrustfulRequestFileTransfer(long submittedJobInfoId);
    Task<FileTransferMethodExt> RequestFileTransfer(long submittedJobInfoId);
    Task CloseFileTransferAsync(long submittedJobInfoId, string publicKey);

    Task<JobFileContentExt[]> DownloadPartsOfJobFilesFromClusterAsync(long submittedJobInfoId, TaskFileOffsetExt[] taskFileOffsets);

    Task<FileInformationExt[]> ListChangedFilesForJobAsync(long submittedJobInfoId);
    Task<byte[]> DownloadFileFromClusterAsync(long submittedJobInfoId, string relativeFilePath);

    Task<dynamic> UploadFileToProjectDirAsync(Stream fileStream, string fileName, long projectId, long clusterId);
    Task<dynamic> UploadJobScriptToProjectDirAsync(Stream fileStream, string fileName, long projectId, long clusterId);
    Task<dynamic> UploadFileToJobExecutionDir(Stream fileStream, string fileName, long submittedJobInfoId, long? submittedTaskInfoId);
    Task<FileTransferMethodExt> ProvideCredentialsAsync(long modelProjectId, long modelClusterId);
}