namespace TicketRush.Modules.Catalog.Data;

/// <summary>
/// Whether the public can see something. Venues and events start as <see cref="Draft"/>: only the people who manage
/// them see a draft. Publishing is one way; nothing goes back to draft. Stored as text ("Draft"), so a reordering of
/// this enum can never silently change what a stored row means.
/// </summary>
internal enum PublicationStatus
{
    Draft,
    Published,
}
