namespace Tammoa.Enums;

/// <summary>Who wrote a chat message: the person (User), the flow's reply (Assistant), or the app telling why there is no reply (Error: the run failed or was stopped).</summary>
public enum ChatRole { User, Assistant, Error }
