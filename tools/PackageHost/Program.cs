using Microsoft.NET.HostModel.AppHost;
if(args.Length!=2)throw new ArgumentException("Template and package directory required");
string root=Path.GetFullPath(args[1]);
HostWriter.CreateAppHost(args[0],Path.Combine(root,"DicomToVideo.exe"),"Application\\DicomToVideo.dll",windowsGraphicalUserInterface:true,assemblyToCopyResourcesFrom:Path.Combine(root,"Application","DicomToVideo.dll"));
