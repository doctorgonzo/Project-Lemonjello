using System;

namespace Unity.Scripting.LifecycleManagement
{
    /// <summary>
    /// Unity 6.7 asks every type with statics to say whether its statics are reset between plays. This engine-free audio
    /// assembly can't reference Unity's attribute, so it declares one of the same name, which Unity's check accepts.
    /// The audio tables are constant.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    internal sealed class NoAutoStaticsCleanupAttribute : Attribute { }
}
