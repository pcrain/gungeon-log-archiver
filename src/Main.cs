using BepInEx;
using BepInEx.Logging;
using BepInEx.Configuration;
using System.IO;
using System.Collections.Generic;
using Mono.Cecil;
using System;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Reflection;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

// only run in BepInEx/patchers
public static class GungeonLogArchiverPatcher
{
    public static IEnumerable<string> TargetDLLs { get; } = new[] { "Assembly-CSharp.dll" };
    public static void Patch(AssemblyDefinition assembly)
    {
      BepInEx.Logging.Logger.Listeners.Add(new FileLogListener());
    }
}

public class FileLogListener : ILogListener
{
    internal static string _CurrentLogPath; // static variable so the BaseUnityPlugin can read it after the preloader sets it

    private readonly StreamWriter _logWriter;

    public FileLogListener()
    {
      // create a new listener for the current log
      _CurrentLogPath = Path.Combine(Paths.BepInExRootPath, $"LogOutput_{DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss")}.log");
      _logWriter = new StreamWriter(_CurrentLogPath, false) { AutoFlush = true };
    }

    public void LogEvent(object sender, LogEventArgs eventArgs)
    {
      _logWriter.WriteLine($"[{eventArgs.Level,-7}:{eventArgs.Source.SourceName,10}] {eventArgs.Data}");
    }

    public void Dispose()
    {
      _logWriter.Dispose();
    }
}

// only run in BepInEx/plugins
[BepInPlugin("pretzel.etg.logarchiver", "GungeonLogArchiver", "1.0.0")]
public class GungeonLogArchiverPlugin : BaseUnityPlugin
{
    public void Awake()
    {
      try
      {
        // read config settings
        var configFile = new ConfigFile(Path.Combine(Paths.ConfigPath, "GungeonLogArchiver.cfg"), true);
        int maxDaysToKeep = configFile.Bind(
          "Main",
          "Max Days",
          30,
          "The maximum number of days to keep logs for. Older logs will be deleted at startup."
          ).Value;
        int maxLogsToKeep = configFile.Bind(
          "Main",
          "Max Logs",
          100,
          "The maximum number of logs to keep. The oldest log will be deleted at startup once this limit is exceeded."
          ).Value;
        bool zipLogFiles = configFile.Bind(
          "Main",
          "Zip Log Files",
          true,
          "Whether log files should be archived in .gz format. This saves disk space and is recommended to leave on."
          ).Value;

        // sanity checks
        if (maxDaysToKeep < 0)
          maxDaysToKeep = 0;
        if (maxLogsToKeep < 0)
          maxLogsToKeep = 0;

        // scan for existing log files
        Regex archivedLogRegex = new Regex(@"LogOutput_([0-9]{4}-[0-9]{2}-[0-9]{2})_[0-9]{2}-[0-9]{2}-[0-9]{2}.log(?:\.gz)?$");
        List<string> oldLogFiles = new();
        foreach (var file in Directory.GetFiles(Paths.BepInExRootPath))
          if (archivedLogRegex.IsMatch(file) && FileLogListener._CurrentLogPath != file)
            oldLogFiles.Add(file);
        oldLogFiles.Sort();
        oldLogFiles.Reverse(); // oldest last

        // delete old log files
        int lastLogFile = oldLogFiles.Count - 1;
        int extraLogFiles = oldLogFiles.Count - maxLogsToKeep;
        DateTime now = DateTime.Now;
        CultureInfo provider = CultureInfo.InvariantCulture;
        int logsDeleted = 0;
        while (lastLogFile >= 0)
        {
          bool delete = false;
          string lastLog = oldLogFiles[lastLogFile];
          if (extraLogFiles > 0)
          {
            delete = true;
            extraLogFiles--;
          }
          else
          {
            string logdate = archivedLogRegex.Match(lastLog).Groups[1].Captures[0].Value;
            int age = (now - DateTime.ParseExact(logdate, "yyyy-MM-dd", provider)).Days;
            if (age > maxDaysToKeep)
              delete = true;
          }
          if (!delete)
            break;
          if (File.Exists(lastLog))
          {
            ++logsDeleted;
            File.Delete(lastLog);
          }
          oldLogFiles.RemoveAt(lastLogFile);
          lastLogFile--;
        }

        // compress old log files
        if (zipLogFiles)
        {
          foreach (string oldLogPath in oldLogFiles)
          {
            if (oldLogPath.EndsWith(".gz"))
              continue;
            string zipPath = oldLogPath+".gz";
            if (!File.Exists(zipPath))
            {
              using (FileStream originalFileStream = File.OpenRead(oldLogPath))
              using (FileStream compressedFileStream = File.Create(zipPath))
              using (GZipStream compressionStream = new GZipStream(compressedFileStream, CompressionMode.Compress, false))
              {
                byte[] buffer = new byte[4096];
                int bytesRead;
                while ((bytesRead = originalFileStream.Read(buffer, 0, buffer.Length)) != 0)
                  compressionStream.Write(buffer, 0, bytesRead);
              }
            }
            File.Delete(oldLogPath);
          }
        }
        Logger.LogInfo($"deleted {logsDeleted} old logs (keeping up to {maxLogsToKeep} logs for up to {maxDaysToKeep} days each)");
      }
      catch (Exception ex)
      {
        Logger.LogError($"an error occurred initializing GungeonLogArchiver: {ex.ToString()}");
      }
    }
}

