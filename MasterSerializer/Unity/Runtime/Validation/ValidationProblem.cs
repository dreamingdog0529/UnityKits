namespace UnityKits.MasterSerializer;

public sealed record ValidationProblem(string TableName, int RowNumber, string ColumnName, string Code, string Message)
{
    public override string ToString() => $"{TableName}!{ColumnName}{RowNumber}: [{Code}] {Message}";
}
