namespace UnityKits.MasterSheet.Core;

public sealed class ValidationProblem
{
    public ValidationProblem(string table, int row, string column, string code, string message)
    {
        Table = table;
        Row = row;
        Column = column;
        Code = code;
        Message = message;
    }

    public string Table { get; }

    public int Row { get; }

    public string Column { get; }

    public string Code { get; }

    public string Message { get; }

    public override string ToString() => $"{Table}!{Column}{Row}: [{Code}] {Message}";
}
