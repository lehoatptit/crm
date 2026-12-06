from datetime import date

from pydantic import BaseModel, Field


class LoginIn(BaseModel):
    email: str
    password: str


class UserIn(BaseModel):
    email: str
    name: str
    role: str = Field("sales", pattern="^(admin|manager|leader|sales)$")
    password: str | None = None
    active: bool = True
    team_id: int | None = None
    skills: str | None = Field(None, max_length=400)
    max_chats: int | None = Field(None, ge=1, le=100)
    accept_chats: bool | None = None


class PasswordIn(BaseModel):
    old_password: str
    new_password: str = Field(min_length=6)


class CustomerIn(BaseModel):
    name: str = Field(min_length=1)
    kind: str = Field("person", pattern="^(person|company)$")
    phone: str | None = None
    email: str | None = None
    company: str | None = None
    address: str | None = None
    source: str | None = None
    tags: str | None = None
    note: str | None = None
    owner_id: int | None = None
    vip: bool = False


class LeadIn(BaseModel):
    name: str = Field(min_length=1)
    phone: str | None = None
    email: str | None = None
    company: str | None = None
    source: str | None = None
    need: str | None = None
    status: str = Field("new", pattern="^(new|contacted|qualified|lost|converted)$")
    owner_id: int | None = None


class DealIn(BaseModel):
    title: str = Field(min_length=1)
    customer_id: int | None = None
    value: float = 0
    stage: str = Field("prospect", pattern="^(prospect|proposal|negotiation|won|lost)$")
    close_date: date | None = None
    note: str | None = None
    owner_id: int | None = None


class TaskIn(BaseModel):
    title: str = Field(min_length=1)
    due_date: date | None = None
    priority: str = Field("normal", pattern="^(low|normal|high)$")
    done: bool = False
    related_type: str | None = Field(None, pattern="^(customer|lead|deal)$")
    related_id: int | None = None
    owner_id: int | None = None


class ActivityIn(BaseModel):
    kind: str = Field("note", pattern="^(note|call|email|meeting)$")
    content: str = Field(min_length=1)
    related_type: str = Field(pattern="^(customer|lead|deal)$")
    related_id: int


class PublicLeadIn(BaseModel):
    name: str = Field(min_length=1, max_length=200)
    phone: str | None = Field(None, max_length=50)
    email: str | None = Field(None, max_length=200)
    company: str | None = Field(None, max_length=200)
    need: str | None = Field(None, max_length=4000)
    source: str | None = Field("website", max_length=100)


class EmailIn(BaseModel):
    purpose: str = Field(min_length=1)


class AskIn(BaseModel):
    question: str = Field(min_length=1, max_length=2000)


class SendIn(BaseModel):
    text: str = Field("", max_length=2000)
    attachments: list[int] = Field(default_factory=list, max_length=10)  # Upload ids from POST /api/uploads


class CloseIn(BaseModel):
    category: str | None = Field(None, max_length=60)
    result: str | None = Field("resolved", max_length=20)
    note: str | None = Field(None, max_length=4000)
    send_survey: bool | None = None


class TicketIn(BaseModel):
    category: str | None = Field(None, max_length=60)
    result: str | None = Field(None, max_length=20)
    note: str | None = Field(None, max_length=4000)


class SurveyIn(BaseModel):
    score: int = Field(ge=1, le=5)
    comment: str | None = Field(None, max_length=2000)
