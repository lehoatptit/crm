using Omini.Shared.Web;

namespace Omini.Crm;

/// <summary>Dữ liệu vào có kiểm tra (tương đương schemas.py). Tên thuộc tính trùng với thực thể để sao chép bằng reflection.</summary>
public interface IInput { void Check(); }

public class CustomerIn : IInput
{
    public string? Name { get; set; }
    public string? Kind { get; set; } = "person";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Company { get; set; }
    public string? Address { get; set; }
    public string? Source { get; set; }
    public string? Tags { get; set; }
    public string? Note { get; set; }
    public int? OwnerId { get; set; }
    public bool Vip { get; set; }

    public void Check()
    {
        V.Req(Name, "name");
        V.Pattern(V.Req(Kind, "kind", 0), "kind", "^(person|company)$");
    }
}

public class LeadIn : IInput
{
    public string? Name { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Company { get; set; }
    public string? Source { get; set; }
    public string? Need { get; set; }
    public string? Status { get; set; } = "new";
    public int? OwnerId { get; set; }

    public void Check()
    {
        V.Req(Name, "name");
        V.Pattern(V.Req(Status, "status", 0), "status", "^(new|contacted|qualified|lost|converted)$");
    }
}

public class DealIn : IInput
{
    public string? Title { get; set; }
    public int? CustomerId { get; set; }
    public double Value { get; set; }
    public string? Stage { get; set; } = "prospect";
    public DateOnly? CloseDate { get; set; }
    public string? Note { get; set; }
    public int? OwnerId { get; set; }

    public void Check()
    {
        V.Req(Title, "title");
        V.Pattern(V.Req(Stage, "stage", 0), "stage", "^(prospect|proposal|negotiation|won|lost)$");
    }
}

public class TaskIn : IInput
{
    public string? Title { get; set; }
    public DateOnly? DueDate { get; set; }
    public string? Priority { get; set; } = "normal";
    public bool Done { get; set; }
    public string? RelatedType { get; set; }
    public int? RelatedId { get; set; }
    public int? OwnerId { get; set; }

    public void Check()
    {
        V.Req(Title, "title");
        V.Pattern(V.Req(Priority, "priority", 0), "priority", "^(low|normal|high)$");
        V.Pattern(RelatedType, "related_type", "^(customer|lead|deal)$");
    }
}

public record ActivityIn(string? Kind, string? Content, string? RelatedType, int? RelatedId)
{
    public void Check()
    {
        V.Pattern(V.Req(Kind ?? "note", "kind", 0), "kind", "^(note|call|email|meeting)$");
        V.Req(Content, "content");
        V.Pattern(V.Req(RelatedType, "related_type", 0), "related_type", "^(customer|lead|deal)$");
        if (RelatedId is null) throw new ApiError(422, "related_id: Field required");
    }
}

public record PublicLeadIn(string? Name, string? Phone, string? Email, string? Company, string? Need, string? Source = "website")
{
    public void Check()
    {
        V.Req(Name, "name", 1, 200);
        V.Opt(Phone, "phone", 50); V.Opt(Email, "email", 200); V.Opt(Company, "company", 200);
        V.Opt(Need, "need", 4000); V.Opt(Source, "source", 100);
    }
}

public record EmailIn(string? Purpose);
public record AskIn(string? Question);
