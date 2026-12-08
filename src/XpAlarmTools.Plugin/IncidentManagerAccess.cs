using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using VideoOS.Platform;
using VideoOS.Platform.Login;
using VideoOS.Platform.Util;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Talks to XProtect Incident Manager through the Incident Manager plugin's own data layer, exactly as its own
    /// Smart Client screens do: GlobalIncidentManagerPluginDtoDALInstanceSelector.GetDtoDALImplementation (set when
    /// that plugin starts in the Smart Client) gives the data layer, signed in as the operator; incidents, their
    /// video clips (sequences) and comments are created with its Create calls, and listed with GetList. The plugin's
    /// assemblies are only reached at run time (they live in its own plugin folder and may not be installed), so
    /// everything here is reflection, and every call is made off the UI thread (they go to the server).
    ///
    /// Times are handed over as UTC: the data layer converts what it is given to UTC (UTC stays as it is) and
    /// returns local times. Permission is the same check Incident Manager's own Save button makes.
    ///
    /// NOT A SUPPORTED API: Incident Manager has no SDK. Checked against XProtect 2026 R1.
    /// </summary>
    internal static class IncidentManagerAccess
    {
        private const string SelectorTypeName = "VideoOS.IM.Plugin.GlobalIncidentManagerPluginDtoDALInstanceSelector";
        private const string DtoAssemblyName = "VideoOS.IM.Common.Dto";
        private const string TypeScope = "{IncidentDetails-Type}";
        private const string StatusScope = "{IncidentDetails-Status}";

        /// <summary>The security kind and action Incident Manager's own screens check before saving.</summary>
        private static readonly Guid SecurityKind = new Guid("743C1A10-C864-4F9F-8A56-57F31E42D1DB");
        private const string WriteAction = "GENERIC_WRITE";

        private static (bool Allowed, DateTime At)? _permission;

        /// <summary>An incident type the operator can choose (Incident Manager's "Type" options).</summary>
        public sealed class IncidentType
        {
            public IncidentType(long? id, string title)
            {
                Id = id;
                Title = title;
            }

            public long? Id { get; }

            public string Title { get; }

            public override string ToString() => Title;
        }

        /// <summary>An incident as listed, with Incident Manager's own object kept for adding to it.</summary>
        public sealed class Listed
        {
            public Listed(IncidentChoice choice, object dto)
            {
                Choice = choice;
                Dto = dto;
            }

            public IncidentChoice Choice { get; }

            public object Dto { get; }
        }

        /// <summary>Incident Manager is installed and running in this Smart Client.</summary>
        public static bool IsInstalled
        {
            get
            {
                try { return SelectorType()?.GetField("GetDtoDALImplementation", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) != null; }
                catch { return false; }
            }
        }

        /// <summary>This user's role may create and change incidents (checked once a minute at most).</summary>
        public static bool MayWrite()
        {
            if (_permission is (bool allowed, DateTime at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(1)) return allowed;
            bool result;
            try
            {
                var item = new Item(EnvironmentManager.Instance.MasterSite.ServerId, Guid.Empty, SecurityKind, string.Empty, FolderType.No, SecurityKind);
                SecurityAccess.CheckPermission(item, WriteAction);
                result = true;
            }
            catch (NotAuthorizedMIPException)
            {
                result = false;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(IncidentManagerAccess), "permission", ex);
                result = false;
            }

            _permission = (result, DateTime.UtcNow);
            return result;
        }

        /// <summary>Incident Manager's incident types, in its own order. Server call: not on the UI thread.</summary>
        public static IReadOnlyList<IncidentType> Types() =>
            Options(TypeScope).Select(o => new IncidentType(Get<long>(o, "Id"), Title(o))).Where(t => t.Title.Length > 0).ToList();

        /// <summary>The newest incidents, newest first. Server call: not on the UI thread.</summary>
        public static IReadOnlyList<Listed> Recent(int count)
        {
            object dal = Service("GetIncidentDAL");
            object paging = New("DtoPaging");
            Set(paging, "Page", 1);
            Set(paging, "CountPerPage", count);
            Set(paging, "Orders", new Dictionary<string, string> { { "Id", "Descending" } });
            object response = Call(dal, "GetList", paging) ?? throw Failed("Incident Manager did not answer.");
            CheckSuccess(response, "Incident Manager did not list its incidents.");

            var types = Options(TypeScope).ToDictionary(o => Get<long>(o, "Id"), Title);
            var statuses = Options(StatusScope).ToDictionary(o => Get<long>(o, "Id"), Title);
            var listed = new List<Listed>();
            foreach (object incident in (Get<object>(response, "Value") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
            {
                if (incident == null) continue;
                listed.Add(new Listed(new IncidentChoice(
                    Get<long>(incident, "Id"),
                    Label(incident, "Type", "TypeId", types),
                    Label(incident, "Status", "StatusId", statuses),
                    Get<DateTime?>(incident, "Start") ?? Get<DateTime?>(incident, "TimeCreated"),
                    Get<string>(incident, "Description") ?? string.Empty,
                    Get<int?>(incident, "SequencesCount") ?? 0), incident));
            }

            return listed.OrderByDescending(l => l.Choice.Id).ToList();
        }

        /// <summary>Creates an incident; returns Incident Manager's object for it. Server call: not on the UI thread.</summary>
        public static object Create(long? typeId, string description, DateTime fromUtc, DateTime toUtc)
        {
            object incident = New("DtoIncident");
            if (typeId != null) Set(incident, "TypeId", typeId.Value);
            Set(incident, "Description", description);
            Set(incident, "Start", (DateTime?)Times.AsUtc(fromUtc));
            Set(incident, "End", (DateTime?)Times.AsUtc(toUtc));
            object response = Call(Service("GetIncidentDAL"), "Create", incident) ?? throw Failed("Incident Manager did not answer.");
            CheckSuccess(response, "Incident Manager did not create the incident.");
            object? created = Get<object>(response, "Value");
            if (created == null || Get<long>(created, "Id") <= 0) throw Failed(Message(response) ?? "Incident Manager did not create the incident.");
            return created;
        }

        public static long IdOf(object incident) => Get<long>(incident, "Id");

        /// <summary>Adds one camera's clip to an incident. Server call: not on the UI thread.</summary>
        public static void AddClip(object incident, Guid camera, string cameraTitle, DateTime fromUtc, DateTime toUtc)
        {
            object sequence = New("DtoIncidentSequence");
            Set(sequence, "CameraId", camera);
            Set(sequence, "CameraTitle", cameraTitle);
            Set(sequence, "StartTime", (DateTime?)Times.AsUtc(fromUtc));
            Set(sequence, "EndTime", (DateTime?)Times.AsUtc(toUtc));
            Set(sequence, "Incident", incident);
            Set(sequence, "IncidentId", (long?)IdOf(incident));
            object response = Call(Service("GetIncidentSequenceDAL"), "Create", sequence) ?? throw Failed("Incident Manager did not answer.");
            CheckSuccess(response, "Incident Manager did not add the clip of " + cameraTitle + ".");
        }

        /// <summary>Adds a comment to an incident. Server call: not on the UI thread.</summary>
        public static void AddComment(object incident, string text)
        {
            object comment = New("DtoIncidentComment");
            Set(comment, "Id", -1L);
            Set(comment, "Comment", text);
            Set(comment, "Incident", incident);
            Set(comment, "IncidentId", IdOf(incident));
            object response = Call(Service("GetIncidentCommentDAL"), "Create", comment) ?? throw Failed("Incident Manager did not answer.");
            CheckSuccess(response, "Incident Manager did not add the comment.");
        }

        // ---- reflection -------------------------------------------------------------------------------------------

        private static Type? SelectorType()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? type = assembly.GetType(SelectorTypeName, false);
                if (type != null) return type;
            }

            return null;
        }

        private static object? _serviceDal;

        /// <summary>A fresh data layer, signed in as the operator (Incident Manager makes one per use too).</summary>
        private static object Dal()
        {
            if (InService) return ServiceDal();
            Type selector = SelectorType() ?? throw Failed("Incident Manager is not installed in this Smart Client.");
            if (!(selector.GetField("GetDtoDALImplementation", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is Delegate make))
            {
                throw Failed("Incident Manager has not started in this Smart Client.");
            }

            return make.DynamicInvoke() ?? throw Failed("Incident Manager has no connection to its server.");
        }

        private static bool InService
        {
            get
            {
                try { return EnvironmentManager.Instance.EnvironmentType == EnvironmentType.Service; }
                catch { return false; }
            }
        }

        /// <summary>
        /// In the Event Server, Incident Manager's own selector cannot make a data layer (it has no signed-in user
        /// and its data layer refuses none), so one is made the same way, signed in as the Event Server and named
        /// "XProtect Rule (Alarm Tools)" in Incident Manager's records.
        /// </summary>
        private static object ServiceDal()
        {
            if (_serviceDal != null) return _serviceDal;
            Type dal = PluginType("VideoOS.IM.Plugin.Service.DALImplementation.DtoRemoteServiceMsUserForcedDAL");
            object uris = PluginType("VideoOS.IM.Plugin.Service.Uris.IM.WebApiUriProvider").GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                ?? throw Failed("Incident Manager's server address is missing.");
            object client = PluginType("VideoOS.IM.Plugin.Service.ExternalAgents.WebApiClient").GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                ?? throw Failed("Incident Manager's connection is missing.");
            string id = "XpAlarmTools";
            try
            {
                LoginSettings? login = LoginSettingsCache.GetLoginSettings(EnvironmentManager.Instance.MasterSite.ServerId);
                string? identity = login?.UserIdentity;
                if (string.IsNullOrWhiteSpace(identity)) identity = login?.UserInformation?.Sid;
                if (!string.IsNullOrWhiteSpace(identity)) id = identity!;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(IncidentManagerAccess), "identity", ex);
            }

            object user = New("DtoMilestoneUser");
            Set(user, "UserName", "XProtect Rule (Alarm Tools)");
            Set(user, "MilestoneUserId", id);
            _serviceDal = Activator.CreateInstance(dal, uris, client, user) ?? throw Failed("Could not make Incident Manager's data layer.");
            return _serviceDal;
        }

        private static Type PluginType(string fullName)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }

            throw Failed("Incident Manager is not installed here (" + fullName.Substring(fullName.LastIndexOf('.') + 1) + " is missing).");
        }

        private static object Service(string getter) => Call(Dal(), getter) ?? throw Failed("Incident Manager's " + getter.Substring(3) + " is missing.");

        /// <summary>Incident Manager's options of one kind (types, statuses…), as it lists them.</summary>
        private static IEnumerable<object> Options(string scope)
        {
            IEnumerable? all = null;
            if (!InService)
            {
                Type selector = SelectorType() ?? throw Failed("Incident Manager is not installed in this Smart Client.");
                all = selector.GetProperty("AllAvailableDynamicalDataOptions", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as IEnumerable;
            }

            if (all == null)
            {
                object response = Call(Service("GetDynamicalDataTypesAndOptionsDAL"), "GetList", new object[] { null! }) ?? throw Failed("Incident Manager did not answer.");
                CheckSuccess(response, "Incident Manager did not list its options.");
                all = Get<object>(response, "Value") as IEnumerable;
            }

            return (all?.Cast<object>() ?? Enumerable.Empty<object>())
                .Where(o => o != null && string.Equals(Get<string>(o, "PropertyScopeStr"), scope, StringComparison.Ordinal))
                .OrderBy(o => Get<long>(o, "Id"))
                .ToList();
        }

        private static string Title(object option) => (Get<string>(option, "Title") ?? Get<string>(option, "Name") ?? string.Empty).Trim();

        /// <summary>An incident's type or status as text: its own object's title, else the option with its id.</summary>
        private static string Label(object incident, string objectProperty, string idProperty, Dictionary<long, string> byId)
        {
            object? option = Get<object>(incident, objectProperty);
            if (option != null && Title(option).Length > 0) return Title(option);
            long? id = Get<long?>(incident, idProperty);
            return id != null && byId.TryGetValue(id.Value, out string? title) ? title : string.Empty;
        }

        private static Type DtoType(string name)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(assembly.GetName().Name, DtoAssemblyName, StringComparison.OrdinalIgnoreCase)) continue;
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
                Type? found = types.FirstOrDefault(t => t.Name == name);
                if (found != null) return found;
            }

            throw Failed("Incident Manager's " + name + " is missing.");
        }

        private static object New(string dtoName) => Activator.CreateInstance(DtoType(dtoName)) ?? throw Failed("Could not make Incident Manager's " + dtoName + ".");

        /// <summary>Calls the public method of that name that takes these arguments, preferring the most derived one.</summary>
        private static object? Call(object target, string name, params object[] args)
        {
            MethodInfo? method = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name == name && Accepts(m.GetParameters(), args))
                .OrderByDescending(m => Depth(m.DeclaringType))
                .FirstOrDefault();
            if (method == null) throw Failed("Incident Manager has no " + name + " where expected.");
            try
            {
                return method.Invoke(target, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new InvalidOperationException(ex.InnerException.Message, ex.InnerException);
            }
        }

        private static bool Accepts(ParameterInfo[] parameters, object[] args)
        {
            if (parameters.Length != args.Length) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] != null && !parameters[i].ParameterType.IsInstanceOfType(args[i])) return false;
            }

            return true;
        }

        private static int Depth(Type? type)
        {
            int depth = 0;
            for (Type? t = type; t != null; t = t.BaseType) depth++;
            return depth;
        }

        private static T Get<T>(object target, string property)
        {
            object? value = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance)?.GetValue(target);
            if (value is T typed) return typed;
            if (value == null) return default!;
            try
            {
                Type wanted = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
                return (T)Convert.ChangeType(value, wanted, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch
            {
                return default!;
            }
        }

        private static void Set(object target, string property, object? value)
        {
            PropertyInfo? info = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            if (info == null || !info.CanWrite) throw Failed("Incident Manager's " + target.GetType().Name + " has no " + property + ".");
            info.SetValue(target, value);
        }

        private static void CheckSuccess(object response, string otherwise)
        {
            if (Get<bool>(response, "Success")) return;
            throw Failed(Message(response) ?? otherwise);
        }

        private static string? Message(object response)
        {
            string? message = Get<string>(response, "Message");
            return string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        }

        private static InvalidOperationException Failed(string message) => new InvalidOperationException(message);
    }
}
