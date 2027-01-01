using System;
namespace Notes;

internal static class SampleNotes
{
    public static readonly (string Title, string Body, DateTime Date)[] Examples =
    [
        ("Launch notes", """
            ## Before we go live

            - [x] Approve the product photos
            - [x] Confirm shipping dates
            - [ ] Review the checkout flow
            - [ ] Schedule the launch email
            - [ ] Send the team a preview link

            ## Announcement draft

            The new store opens this Friday. Get a first look at our spring collection and save your favorites for launch day.
            """, new DateTime(2026, 5, 14, 10, 24, 0)),
        ("Design review", """
            ## Product page

            Lead with the blue canvas bag. The close-up of the stitching works best as the second photo.

            ## Next pass

            - [x] Update the cover image
            - [ ] Check the mobile crop
            - [ ] Try a shorter headline
            """, new DateTime(2026, 5, 13, 15, 0, 0)),
        ("Roadmap", """
            ## This month

            - [ ] Open the new store
            - [ ] Collect feedback from the first ten customers
            - [ ] Publish the care guide

            ## Up next

            Try a small run of the travel pouch in two colors. Ask the studio for a sample before placing the order.
            """, new DateTime(2026, 5, 12, 14, 0, 0)),
        ("Release calendar", """
            ## Friday, May 15

            Open the store at 9 AM. Send the launch email after the first successful checkout.

            ## Monday, May 18

            Review weekend orders and send the first batch to the studio.
            """, new DateTime(2026, 5, 11, 11, 0, 0)),
        ("Ideas", """
            ## From the sketchbook

            A pocket notebook that slips into the front of the bag. Try a lay-flat binding and a cover made from studio offcuts.

            ## Things to try

            - [ ] Sketch three cover patterns
            - [ ] Test the paper with a fountain pen
            """, new DateTime(2026, 5, 8, 17, 0, 0))
    ];
}
