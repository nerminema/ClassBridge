# Google Forms submissions in ClassBridge

## Teacher accounts with OAuth

### Administrator setup

1. Back up the database. Stop the app, restore packages and build. Use ClassBridge as startup and Package Manager Console default project. Run `Update-Database` to add TeacherGoogleConnections and the two optional assignment fields.
2. Enable Google Forms API. In Google Auth Platform configure Branding, Audience and Data Access. For external testing add the teachers' Google addresses under Test users. Request openid, email, https://www.googleapis.com/auth/forms.body.readonly and https://www.googleapis.com/auth/forms.responses.readonly.
3. In Clients create a Web application. Register the exact authorized redirect URI `https://localhost:7291/oauth/google-forms/callback` and use the HTTPS launch profile. For production add the public HTTPS origin with the same path. Configure trusted proxy forwarding when applicable.
4. In the server project's Manage User Secrets, merge these two keys into the existing root JSON object. Keep any other values.

```json
{
  "GoogleForms:ClientId": "YOUR_WEB_CLIENT_ID",
  "GoogleForms:ClientSecret": "YOUR_WEB_CLIENT_SECRET"
}
```

Restart the server. Keep both values on the server. In production use deployment secrets and a persistent, access-controlled ASP.NET Core Data Protection key ring protected at rest and shared across replicas. Losing those keys requires reconnecting. Run the polling service on a continuously available instance. External testing grants for Forms expire after seven days. Review Google verification requirements before production.

### Teacher workflow

1. Open Teacher dashboard → Google Forms and select Connect with Google. Grant both Forms read permissions. Confirm the linked address.
2. Set Google Forms email collection to Verified, restrict to one response, review answer keys and publish for the intended students.
3. Edit an existing assignment or create one. Paste the editor address ending in /edit into Automatic sync. Save and publish the assignment. The server fetches the responder URL. The editor link stays in the teacher workflow.
4. Have a student submit with their linked email after assignment creation. Leave the app running, wait five minutes, refresh Submissions and review before publishing grades. No individual assignment secrets are needed.
5. To stop a single mapping, clear the editor field, review the optional responder link, and save. Disconnect in Settings to stop all OAuth imports for your account. Disconnect deletes the local credential. Revoke Google access separately under Google Account → Connections. Reconnect to resume linked assignments.

### Upgrading from the service account

Existing configuration mappings continue for untouched assignments. Saving a valid editor URL opts that assignment into OAuth and takes precedence over the service account. Removing the URL or disconnecting does not reactivate the old mapping. Remove obsolete configuration entries after migration. Keep any still-needed service account credentials private.

### Automated checks

Run `dotnet run --project tests/FormsSmoke` with the .NET 10 SDK. The isolated test host simulates Google's endpoints and uses EF InMemory. Test actual consent, SQL transactions and production hosting separately.

## Legacy service account setup

1. Use the server project ClassBridge as the startup project and Package Manager Console default. Back up the development database, stop the app, restore packages, build and run `Update-Database`. The new nullable GoogleResponseKey tracks the source. No mappings means no Google calls.
2. In [Google Cloud](https://console.cloud.google.com/apis/library/forms.googleapis.com), select a project and enable Google Forms API. Create a dedicated service account without project roles. Use Application Default Credentials. On a compatible Google host, prefer an attached service account. For local Windows development, if your organization permits a service account JSON key, store it outside the repository and web root in a private folder. Set the Windows user environment variable `GOOGLE_APPLICATION_CREDENTIALS` to its full file path. Restart Visual Studio. Never commit or send the key.
3. Create a new test quiz with scored questions. Set Collect email addresses to Verified, limit to one response and publish for the intended students. Grant the service account access to the form and its responses as a collaborator. This may grant editor privileges, so use a dedicated test form. The integration requests read-only body and response scopes. If your organization disallows sharing, contact its Google Workspace administrator.
4. In ClassBridge create and publish a new assignment. Paste the full responder link ending in /viewform, optionally followed by a query. Short URLs work for opening only. Note the numeric ID in /assignments/42. Find the separate editor ID in https://docs.google.com/forms/d/EDITOR_ID/edit.
5. In ClassBridge (server) choose Manage User Secrets. Merge this section into the existing root object, preserving all other settings. Replace both example values. A separate form per assignment avoids accidental reuse.

```json
{
  "GoogleForms": {
    "Assignments": {
      "42": "EDITOR_ID"
    }
  }
}
```

6. Start the server. Submit once with the Google account matching the student's linked ClassBridge login email. Check the teacher's submissions after five minutes and refresh. A score of 8/10 on a 20-point assignment becomes 16/20. Publish inside ClassBridge after review. Run another cycle and check there is still one submission. Try a manual grade change and confirm that the next poll preserves it.
7. Remove the mapping and restart to stop polling. Existing submissions remain. Revoke access and retire unused credentials after testing.

## Behavior and troubleshooting

- The server polls on startup and every five minutes while running. Keep the app running. No webhook or public localhost URL is needed. Each cycle reads all pages for each configured published, non-archived assignment, including earlier responses submitted since assignment creation. Remove finished mappings to reduce API usage.
- Only verified email collection and an exact matching full responder form ID are supported. Unknown, disabled or ambiguous accounts, unpaid or inactive group members, multiple eligible responses for one email and disallowed late responses are skipped. Check server logs for counts. HTTP 403 usually means API or sharing permissions. HTTP 404 can indicate the wrong editor ID or missing access.
- Answers use the current question labels. Uploads include filenames only. Text exceeding 8000 characters is skipped. Keep quiz point values stable. An absent total remains ungraded. A valid total scales to the assignment maximum and respects the late maximum. Check partially graded quizzes manually before publishing.
- New imports never replace local submissions. Updated answers and scores for the same response sync until publication or a local edit. A student should avoid manual submission while waiting for import. Google and ClassBridge publish grades independently.
