// Silverdash360 Update: a plugin that updates Silverdash360 1.1.0, which can't update itself on the console. 1.1.0 is
// built as one file, and the console doesn't let a running app move the file it keeps open, its default.xex, so its own
// updater puts every file back and says the update failed.
//
// This runs inside 1.1.0 and has its updater do the parts that work: find the latest release, download its zip, check
// it and unpack it into _release. Then, instead of moving the files itself, it writes the moves down as a job for
// updater.xex (the Xbox 360 ADK's native\updater), copies that program into the dashboard's updater folder, and starts
// it: Silverdash ends, the program moves the files while none is in use, and starts the new version.
//
// A later Silverdash360 updates itself, and the store no longer lists this plugin there (maxSilverdash). Where it is
// still installed it does nothing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Silverdash360.Core;
using Silverdash360.Lists;
using Silverdash360.Model;
using Silverdash360.Plugins;
using Silverdash360.Services;
using Silverdash360.Services.Files;

[assembly: SilverdashPlugin("silverdash-updater", typeof(Digiex.SilverdashUpdater.Plugin), 1)]

namespace Digiex.SilverdashUpdater;

public sealed class Plugin : IPlugin
{
    public void Start(PluginHost host)
    {
        // A PC's Silverdash updates itself, and updater.xex is the console's.
        if (!OnConsole())
        {
            host.Log("not a console's Silverdash360: nothing to do");
            return;
        }
        try
        {
            Begin(host);
        }
        catch (Exception e)
        {
            // A later Silverdash, whose updater isn't the one this knows.
            host.Log("nothing to do here: {0}", e.Message);
        }
    }

    public void Stop()
    {
    }

    // The platform Silverdash was built for, as its store has it; where that can't be read, whatever isn't Windows.
    // (The console's runtime doesn't answer OperatingSystem's other questions as a console.)
    static bool OnConsole()
    {
        try
        {
            FieldInfo platform = typeof(PluginHost).Assembly.GetType("Silverdash360.Services.Store.StoreApp")
                ?.GetField("ThisPlatform", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (platform != null)
            {
                return (string)platform.GetRawConstantValue() == "xbox360";
            }
        }
        catch (Exception)
        {
        }
        return !OperatingSystem.IsWindows();
    }

    // Everything that names 1.1.0's own code, its updater above all, is in Session: where a later Silverdash has it
    // otherwise, this fails as it is compiled, Start says so in the log, and the plugin itself still loads.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Begin(PluginHost host)
    {
        new Session(host).Start();
    }
}

/// <summary>The update of a Silverdash360 1.1.0, through its own updater.</summary>
sealed class Session
{
    // The last version that needs this.
    static readonly Version Last = new Version(1, 1, 0);

    const string StageFolder = "_release", UnpackedFolder = "files", ZipName = "release.zip", RetiredFolder = "bak";
    const string UpdaterFolder = "updater", UpdaterName = "updater.xex", JobName = "update.job", DoneName = "update.done";
    static readonly string[] NotInstalled = { "LICENSE.md", "INSTALL.txt" };
    // Placed last, once everything they load is in place, as 1.1.0's own updater has them.
    static readonly string[] PlacedLast = { "Silverdash360.dll", "default.xex" };

    readonly PluginHost host;
    UpdateService service;
    UpdateService.Release found;
    string state;
    bool working;
    DateTime shown;

    public Session(PluginHost host)
    {
        this.host = host;
    }

    public void Start()
    {
        if (UpdateService.Current > Last)
        {
            host.Log("Silverdash360 {0} updates itself: nothing to do", UpdateService.Current);
            return;
        }
        service = new UpdateService(host.Files);
        state = host.Text("Checking", "Looking for a newer version");
        host.AddTitles(new Titles(this));
        host.AddMainSetting(() => new MenuEntry { Id = "silverdash-updater", Title = host.Name, Detail = state, Run = Begin });
        LookWhereTold();
        Background.OnUi(() => Look(false));
        TakeUpdatePage(60);
    }

    // 1.1.0's own update page offers the release and then fails to install it. Its "update now" is made this plugin's:
    // the page shows its bar and what's going on as it would, and the files are put in place by updater.xex. The
    // page isn't a plugin's to change, so its parts are found by the names 1.1.0 gave them, which is the one version
    // this runs in; where one isn't found the page is left as it is, and the entry in Apps and settings still works.
    // Plugins start before the dashboard has made its frame: it is looked for again, each second for a minute.
    void TakeUpdatePage(int tries)
    {
        try
        {
            const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            // By its get method: a build's trimming can leave a property's methods and take the property itself.
            MethodInfo get = typeof(UpdateService).Assembly.GetType("Silverdash360.Dashboard", true).GetMethod("get_Frame", Static)
                ?? throw new MissingMemberException("Dashboard", "Frame");
            object frame = get.Invoke(null, null);
            if (frame == null)
            {
                if (tries > 0)
                {
                    new System.Threading.Thread(() =>
                    {
                        System.Threading.Thread.Sleep(1000);
                        Background.OnUi(() => TakeUpdatePage(tries - 1));
                    }) { IsBackground = true }.Start();
                }
                else
                {
                    host.Log("the update page is left as it is: the dashboard has no frame");
                }
                return;
            }
            EventInfo navigated = frame.GetType().GetEvent("Navigated") ?? throw new MissingMemberException(frame.GetType().Name, "Navigated");
            MethodInfo opened = typeof(Session).GetMethod(nameof(Opened), BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMemberException("Session", "Opened");
            if (navigated.AddMethod == null || navigated.EventHandlerType == null)
            {
                throw new MissingMemberException(frame.GetType().Name, "Navigated's add");
            }
            navigated.AddEventHandler(frame, Delegate.CreateDelegate(navigated.EventHandlerType, this,
                typeof(Session).GetMethod(nameof(Opened), BindingFlags.Instance | BindingFlags.NonPublic)));
            // The page may be open already: the dashboard's own check at the start offers what it finds.
            Opened(Part(frame, "Content"));
        }
        catch (Exception e)
        {
            host.Log("the update page is left as it is: {0}", e);
        }
    }

    // On the UI thread, once a page has opened and filled itself in.
    void Opened(object page)
    {
        open = null;
        if (page == null || page.GetType().FullName != "Silverdash360.Pages.UpdatePage")
        {
            return;
        }
        open = page;
        try
        {
            UpdateService.Release offered = Part(page, "release") as UpdateService.Release;
            System.Collections.IEnumerable choices = Part(Part(page, "actions"), "Items") as System.Collections.IEnumerable;
            object now = choices?.Cast<object>().FirstOrDefault();
            if (offered == null || now == null)
            {
                return;
            }
            now.GetType().GetField("Run").SetValue(now, (Action)(() => BeginOn(page, offered)));
            host.Log("the update page's own update goes through this plugin");
            // An update begun already, by itself or from Apps: the page shows how far it is, not its choices.
            if (working && onPage == null)
            {
                Show(page);
            }
        }
        catch (Exception e)
        {
            host.Log("the update page is left as it is: {0}", e);
        }
    }

    // The page being updated from, and its own way of showing how far it has got; null from Apps or settings.
    object onPage;
    // The update page while it is the one open.
    object open;

    // On the UI thread: "update now" on the update page, which then looks as it does for an install of its own.
    void BeginOn(object page, UpdateService.Release release)
    {
        if (working)
        {
            return;
        }
        Show(page);
        found = release;
        Begin();
    }

    // On the UI thread: the page as it looks for an install of its own, its bar in place of its choices.
    void Show(object page)
    {
        try
        {
            Put(page, "installing", true);
            Put(Part(page, "Legend"), "Text", "");
            Put(Part(page, "StatusText"), "Text", "");
            Put(Part(page, "actions"), "IsVisible", false);
            Put(Part(page, "progressPanel"), "IsVisible", true);
            onPage = page;
        }
        catch (Exception e)
        {
            host.Log("the update page doesn't show the update: {0}", e.Message);
            onPage = null;
        }
    }

    // On the UI thread: the page as it is after an install that failed, with its choices back and why.
    void GiveBack(string problem)
    {
        object page = onPage;
        onPage = null;
        if (page == null)
        {
            return;
        }
        try
        {
            Put(page, "installing", false);
            Put(Part(page, "progressPanel"), "IsVisible", false);
            object actions = Part(page, "actions");
            Put(actions, "IsVisible", true);
            Put(Part(page, "StatusText"), "Text", problem);
            // As the page does it: the kit's own way of giving a control the pad.
            actions.GetType().Assembly.GetType("Adk360.Controls.FocusHelper", true)
                .GetMethods(BindingFlags.Static | BindingFlags.Public).First(m => m.Name == "Focus" && m.GetParameters().Length == 1)
                .Invoke(null, new[] { actions });
        }
        catch (Exception e)
        {
            host.Log("the update page wasn't put back: {0}", e.Message);
        }
    }

    // A field or property of an object's, its own or inherited, by name.
    static object Part(object of, string name)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (Type type = of?.GetType(); type != null; type = type.BaseType)
        {
            FieldInfo field = type.GetField(name, Any);
            if (field != null)
            {
                return field.GetValue(of);
            }
            PropertyInfo property = type.GetProperty(name, Any);
            if (property != null)
            {
                return property.GetValue(of);
            }
        }
        throw new MissingMemberException(of?.GetType().Name ?? "null", name);
    }

    static void Put(object of, string name, object value)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (Type type = of?.GetType(); type != null; type = type.BaseType)
        {
            FieldInfo field = type.GetField(name, Any);
            if (field != null)
            {
                field.SetValue(of, value);
                return;
            }
            PropertyInfo property = type.GetProperty(name, Any);
            if (property != null && property.CanWrite)
            {
                property.SetValue(of, value);
                return;
            }
        }
        throw new MissingMemberException(of?.GetType().Name ?? "null", name);
    }

    // On the UI thread. The latest release, by 1.1.0's own check (which a test points at a server of its own).
    void Look(bool tell)
    {
        service.Check(UpdateService.Current, true, (release, why) =>
        {
            found = release;
            state = release != null
                ? host.Text("Ready", "Update to {0}").Replace("{0}", release.Name ?? release.Tag)
                : why ?? host.Text("None", "No newer version");
            if (release != null && !tell && StartsItself(release.Tag))
            {
                host.Log("{0} is out: updating without being asked", release.Tag);
                Begin();
                // The dashboard's own check may have opened its page with the same release meanwhile.
                if (working && open != null && onPage == null)
                {
                    Show(open);
                }
            }
            else if (release != null || tell)
            {
                host.ShowStatus(release != null
                    ? host.Text("ReadyHint", "{0} is out: choose {1} in Apps or in settings to update").Replace("{0}", release.Name ?? release.Tag).Replace("{1}", host.Name)
                    : state);
            }
        });
    }

    // Whether the update found at the start is begun without being asked: once for each release, so one that fails
    // isn't downloaded again at every start; after that it waits to be chosen. Data\silverdash-updater.txt, in
    // Silverdash360's folder, has the release last begun this way; a * there has every one wait to be chosen.
    bool StartsItself(string tag)
    {
        try
        {
            XboxFileSystem files = host.Files;
            string folder = AppFolder.Path(files);
            if (folder == null || files.IsReadOnly(folder) || string.IsNullOrEmpty(tag))
            {
                return false;
            }
            string note = folder + "/Data/" + StartedName;
            string from = "";
            if (files.Stat(note) != null)
            {
                string[] lines = System.Text.Encoding.UTF8.GetString(files.ReadAllBytes(note)).Replace("\r", "").Split('\n');
                string last = lines[0].Trim();
                if (last == "*" || last == tag)
                {
                    return false;
                }
                from = string.Join("", lines.Skip(1).Where(l => l.StartsWith(FromMark)).Take(1).Select(l => "\n" + l));
            }
            if (files.Stat(folder + "/Data") == null)
            {
                files.CreateDirectory(folder + "/Data");
            }
            Write(files, note, System.Text.Encoding.UTF8.GetBytes(tag + from));
            return true;
        }
        catch (Exception e)
        {
            host.Log("not begun by itself: {0}", e.Message);
            return false;
        }
    }

    const string StartedName = "silverdash-updater.txt", FromMark = "from ";

    // A line "from <address>" after the note's first has the releases looked for there in place of GitHub, as 1.1.0's
    // own check is told by its debug server: for a test, or a mirror.
    void LookWhereTold()
    {
        try
        {
            XboxFileSystem files = host.Files;
            string folder = AppFolder.Path(files);
            string note = folder == null ? null : folder + "/Data/" + StartedName;
            if (note == null || files.Stat(note) == null)
            {
                return;
            }
            string line = System.Text.Encoding.UTF8.GetString(files.ReadAllBytes(note)).Replace("\r", "").Split('\n').Skip(1)
                .FirstOrDefault(l => l.StartsWith(FromMark));
            if (line != null && line.Length > FromMark.Length)
            {
                UpdateService.Source = line.Substring(FromMark.Length).Trim();
                host.Log("releases are looked for at {0}", UpdateService.Source);
            }
        }
        catch (Exception e)
        {
            host.Log("the note isn't read: {0}", e.Message);
        }
    }

    // On the UI thread: A on the app, or on the entry in settings; or the start, for a release it hasn't begun before.
    void Begin()
    {
        if (working)
        {
            host.ShowStatus(state);
            return;
        }
        if (found == null)
        {
            host.ShowStatus(host.Text("Checking", "Looking for a newer version"));
            Look(true);
            return;
        }
        working = true;
        UpdateService.Release release = found;
        Tell(host.Text("Downloading", "Downloading {0}").Replace("{0}", release.Name ?? release.Tag), -1);
        Background.Run(() => Prepare(release), (program, error) =>
        {
            if (error != null)
            {
                working = false;
                state = host.Text("Failed", "The update failed: {0}").Replace("{0}", error.Message);
                host.Log("not updated: {0}", error);
                host.ShowStatus(state);
                GiveBack(state);
                return;
            }
            state = host.Text("Restarting", "Restarting to finish the update");
            host.ShowStatus(state);
            host.Log("starting {0}", program);
            // Returns only when it couldn't be started.
            string refused = host.Launch(program, null, null);
            working = false;
            state = refused;
            host.ShowStatus(refused);
            GiveBack(refused);
        });
    }

    // On a worker thread: downloads and unpacks the release as 1.1.0's updater does, then writes the job its swap
    // would have been. The program to start.
    string Prepare(UpdateService.Release release)
    {
        XboxFileSystem files = host.Files;
        string folder = AppFolder.Path(files);
        if (folder == null || files.IsReadOnly(folder))
        {
            throw new IOException(host.Text("ReadOnly", "Silverdash360's folder can't be written"));
        }
        string program = Path.Combine(host.Folder, "Assets", UpdaterName);
        if (!File.Exists(program))
        {
            throw new IOException(UpdaterName + " is missing from the plugin");
        }
        Action<string, double> progress = Tell;
        string stage = (string)Call(service, "Stage", folder);
        string zip = stage + "/" + ZipName;
        Call(service, "Download", release, zip, progress);
        string unpacked = stage + "/" + UnpackedFolder;
        files.CreateDirectory(unpacked);
        object installer = typeof(UpdateService).GetField("installer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(service);
        Tell(host.Text("Unpacking", "Unpacking {0}").Replace("{0}", release.Name ?? release.Tag), -1);
        Call(installer, "Extract", zip, unpacked, progress, release.Name ?? release.Tag);
        foreach (string needed in PlacedLast)
        {
            if (files.Stat(unpacked + "/" + needed) == null)
            {
                throw new IOException(host.Text("OtherBuild", "The release has no {0}: it isn't a build for this console").Replace("{0}", needed));
            }
        }
        // The zip has done its part, and the drive may be short of room.
        try
        {
            files.Delete(zip, false);
        }
        catch (Exception e)
        {
            host.Log("{0} not deleted: {1}", zip, e.Message);
        }

        List<string> paths = new List<string>();
        Collect(files, unpacked, "", paths);
        // The console's drives take names of 42 characters, and updater.xex refuses a job with a longer one.
        string longName = paths.SelectMany(p => p.Split('/')).FirstOrDefault(name => Encoding.UTF8.GetByteCount(name) > 42);
        if (longName != null)
        {
            throw new IOException(longName + ": the name is too long for the console");
        }
        // A release that brings an updater of its own (1.2.0 and later: updater/ among its files) has those files put
        // in place here, and its updater.xex is the program that runs: the job leaves them out, as a running program
        // can't move itself aside.
        List<string> brought = paths.Where(p => p.StartsWith(UpdaterFolder + "/", StringComparison.OrdinalIgnoreCase)).ToList();
        paths = paths.Except(brought).ToList();
        List<string> job = Job(files, folder, unpacked, paths);
        string updater = folder + "/" + UpdaterFolder;
        if (files.Stat(updater) == null)
        {
            files.CreateDirectory(updater);
        }
        bool own = false;
        foreach (string relative in brought)
        {
            string parent = relative.Substring(0, relative.LastIndexOf('/'));
            if (files.Stat(folder + "/" + parent) == null)
            {
                files.CreateDirectory(folder + "/" + parent);
            }
            Write(files, folder + "/" + relative, files.ReadAllBytes(unpacked + "/" + relative));
            own |= string.Equals(relative, UpdaterFolder + "/" + UpdaterName, StringComparison.OrdinalIgnoreCase);
        }
        foreach (string old in new[] { JobName, DoneName })
        {
            if (files.Stat(updater + "/" + old) != null)
            {
                files.Delete(updater + "/" + old, false);
            }
        }
        if (!own)
        {
            Write(files, updater + "/" + UpdaterName, File.ReadAllBytes(program));
        }
        // The job last: with it there, the program has everything it needs.
        Write(files, updater + "/" + JobName, Encoding.UTF8.GetBytes(string.Join("\n", job) + "\n"));
        host.Log("{0} files to place, {1} steps, {2}", paths.Count, job.Count - 1,
                 own ? "by the release's own updater.xex" : "by this plugin's updater.xex");
        return updater + "/" + UpdaterName;
    }

    // The steps: each new file into its place, the one there into bak under its own path; the DLLs the new build doesn't
    // name into bak, as its host loads every DLL beside it; the host and Silverdash360.dll last; then the staging folder
    // away. Paths are from the dashboard's folder, with /.
    List<string> Job(XboxFileSystem files, string folder, string unpacked, List<string> paths)
    {
        string staged = StageFolder + "/" + UnpackedFolder + "/";
        // The version before the one replaced goes first, and has to: a file left there would be in a move's way.
        List<string> job = new List<string> { "adk360-job 1", "rmtree\t" + RetiredFolder };
        Action<string> place = relative =>
        {
            if (files.Stat(folder + "/" + relative) != null)
            {
                job.Add("move\t" + relative + "\t" + RetiredFolder + "/" + relative);
            }
            job.Add("move\t" + staged + relative + "\t" + relative);
        };
        foreach (string relative in paths.Where(p => !IsPlacedLast(p)))
        {
            place(relative);
        }
        foreach (string name in Unlisted(files, folder, unpacked, paths))
        {
            job.Add("move\t" + name + "\t" + RetiredFolder + "/" + name);
        }
        foreach (string relative in paths.Where(IsPlacedLast))
        {
            place(relative);
        }
        job.Add("?rmtree\t" + StageFolder);
        return job;
    }

    static bool IsPlacedLast(string relative)
    {
        return PlacedLast.Any(name => string.Equals(relative, name, StringComparison.OrdinalIgnoreCase));
    }

    // The files under a folder, as paths from it, without the ones a release has for people and not for the dashboard.
    static void Collect(XboxFileSystem files, string folder, string prefix, List<string> paths)
    {
        foreach (FileEntry entry in files.List(folder))
        {
            if (entry.IsDirectory)
            {
                Collect(files, folder + "/" + entry.Name, prefix + entry.Name + "/", paths);
            }
            else if (prefix.Length > 0 || Array.IndexOf(NotInstalled, entry.Name) < 0)
            {
                paths.Add(prefix + entry.Name);
            }
        }
    }

    // The DLLs beside the host that the new build's file list doesn't name, nor its list of native images, plugins'
    // copies left out: what 1.1.0's updater moves into bak. None when the new build has no list.
    List<string> Unlisted(XboxFileSystem files, string folder, string unpacked, List<string> paths)
    {
        List<string> names = new List<string>();
        HashSet<string> listed = (HashSet<string>)Call(service, "ReadLines", unpacked + "/files.txt");
        if (listed == null)
        {
            return names;
        }
        HashSet<string> images = (HashSet<string>)Call(service, "ReadLines", unpacked + "/ni.txt");
        HashSet<string> plugins = (HashSet<string>)Call(service, "PluginCopies", folder);
        HashSet<string> placed = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        foreach (FileEntry entry in files.List(folder))
        {
            if (!entry.IsDirectory && entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                !placed.Contains(entry.Name) && !listed.Contains(entry.Name) && (images == null || !images.Contains(entry.Name)) &&
                !plugins.Contains(BaseName(entry.Name)))
            {
                names.Add(entry.Name);
            }
        }
        return names;
    }

    static string BaseName(string name)
    {
        foreach (string suffix in new[] { ".ni.dll", ".dll", ".tried" })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - suffix.Length);
            }
        }
        return name;
    }

    static void Write(XboxFileSystem files, string path, byte[] bytes)
    {
        using (Stream stream = files.CreateStream(path))
        {
            stream.Write(bytes, 0, bytes.Length);
        }
    }

    // A method of 1.1.0's that isn't public, by name and number of arguments; what it throws is thrown as its own.
    static object Call(object target, string name, params object[] arguments)
    {
        MethodInfo method = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == arguments.Length);
        if (method == null)
        {
            throw new MissingMethodException(target.GetType().Name, name);
        }
        try
        {
            return method.Invoke(target, arguments);
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    // From any thread: what's going on, in the footer and in settings; a fraction below 0 is one that isn't known.
    void Tell(string text, double fraction)
    {
        string line = fraction < 0 ? text : text + " " + (int)(Math.Min(1, fraction) * 100) + " %";
        state = line;
        DateTime now = DateTime.UtcNow;
        if (fraction >= 0 && (now - shown).TotalMilliseconds < 700)
        {
            return;
        }
        shown = now;
        Background.OnUi(() =>
        {
            host.ShowStatus(line);
            if (onPage != null)
            {
                try
                {
                    Call(onPage, "ShowProgress", text, fraction);
                }
                catch (Exception e)
                {
                    host.Log("the update page doesn't show the update: {0}", e.Message);
                    onPage = null;
                }
            }
        });
    }

    sealed class Titles : ITitleSource
    {
        readonly Session plugin;

        public Titles(Session plugin) => this.plugin = plugin;

        public IEnumerable<PluginTitle> List()
        {
            PluginHost host = plugin.host;
            yield return new PluginTitle
            {
                Key = "update",
                Name = host.Name,
                Kind = TitleKind.App,
                Publisher = "Digiex",
                Description = host.Text("Description",
                    "Updates Silverdash360 1.1.0 to the latest version. 1.1.0's own update can't replace the dashboard's " +
                    "program while it runs, so this downloads the new version, restarts the dashboard and swaps the files " +
                    "while it is closed. A starts it; the dashboard comes back as the new version."),
                Icon = () =>
                {
                    string icon = Path.Combine(host.Folder, "Assets", "icon.png");
                    return File.Exists(icon) ? File.ReadAllBytes(icon) : null;
                },
                Start = plugin.Begin,
            };
        }
    }
}
