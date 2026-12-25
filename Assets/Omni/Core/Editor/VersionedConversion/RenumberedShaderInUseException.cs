using System;

namespace Omni.VersionedConversion
{
    /// <summary>入れ替えると GUID が変わる Shader を、まだ使っているものがあります。</summary>
    internal sealed class RenumberedShaderInUseException : InvalidOperationException
    {
        internal RenumberedShaderInUseException(string user)
            : base("A Shader whose GUID will change is still used by " + user + ".") => User = user;

        internal string User { get; }
    }
}
