using System;

namespace Unity.Scripting.LifecycleManagement
{
    /// <summary>
    /// Unity 6.7 asks every type with statics to say whether its statics are reset between plays. This engine-free
    /// assembly can't reference Unity's attribute, so it declares one of the same name, which Unity's check accepts.
    /// The settings slots are meant to last (each play reloads them from the assets at start).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    internal sealed class NoAutoStaticsCleanupAttribute : Attribute { }
}
