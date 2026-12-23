
param(
    [string]$Api = 'http://localhost:5184',
    [string]$Mailbox = 'http://127.0.0.1:58025',
    [Parameter(Mandatory=$true)][string]$TestSql
)
$ErrorActionPreference='Stop'
if(-not ([Uri]$Api).IsLoopback -or -not ([Uri]$Mailbox).IsLoopback){throw 'Loopback required'}
$b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder($TestSql)
if($b.InitialCatalog -notlike 'JobPortalDb_DotTest_*' -or $b.DataSource -notlike 'localhost*'){throw 'Only isolated local test database is allowed'}
$alias='dot.reset.'+[Guid]::NewGuid().ToString('N')
$mail="$alias@example.test"
$password='A4'+[Guid]::NewGuid().ToString('N')
$updated='D8'+[Guid]::NewGuid().ToString('N')
function Call([string]$method,[string]$path,$data,[int]$expected,[string]$bearer=''){
    $p=@{Uri="$Api$path";Method=$method;UseBasicParsing=$true;TimeoutSec=8}
    if($data){$p.Body=ConvertTo-Json -InputObject $data -Compress; $p.ContentType='application/json'}
    if($bearer){$p.Headers=@{Authorization="Bearer $bearer"}}
    try{$r=Invoke-WebRequest @p; $status=[int]$r.StatusCode}
    catch { if(-not $_.Exception.Response){throw}; $status=[int]$_.Exception.Response.StatusCode; $r=$null }
    if($status -ne $expected){throw "$method $path expected $expected, got $status"}
    if($r -and $r.Content -and $r.Headers['Content-Type'] -like '*json*'){return $r.Content | ConvertFrom-Json}
}
function Messages(){
    (Invoke-RestMethod "$Mailbox/api/v2/messages?limit=100" -TimeoutSec 8).items |
    Where-Object { @($_.To | Where-Object { $_.Mailbox -eq $alias -and $_.Domain -eq 'example.test' }).Count -gt 0 }
}
$db = New-Object System.Data.SqlClient.SqlConnection($TestSql)
$db.Open()
try{
    $user=Call POST '/api/auth/register' @{fullName='Fictional SMTP Test';email=$mail;password=$password} 201
    if($user.role -ne 'Candidate'){throw 'Wrong role'}
    if(-not (Messages | Where-Object {$_.Content.Headers.Subject -like '*Welcome*'})){throw 'Welcome message not captured'}
    $first=Call POST '/api/auth/login' @{email=$mail;password=$password} 200
    Call POST '/api/auth/forgot-password' @{email=$mail} 202 | Out-Null
    Call POST '/api/auth/forgot-password' @{email="missing.$mail"} 202 | Out-Null
    $messages=Messages | Where-Object {$_.Content.Headers.Subject -like '*Password reset*'}
    if(@($messages).Count -ne 1){throw 'Expected one password reset email'}
    $body = ($messages | Select-Object -First 1).Content.Body -replace '=\r?\n',''
    $body = [regex]::Replace($body, '=([0-9A-Fa-f]{2})', { param($m) [string][char][Convert]::ToInt32($m.Groups[1].Value,16) })
    $m=[regex]::Match($body,'/api/auth/reset-form#([A-Za-z0-9_-]{43})')
    if(-not $m.Success){throw 'Mail reset link not found'}
    Call GET '/api/auth/reset-form' $null 200 | Out-Null
    $token=$m.Groups[1].Value
    $q=$db.CreateCommand(); $q.CommandText='SELECT COUNT(*) FROM dbo.PasswordResetTokens p JOIN dbo.Users u ON u.UserId=p.UserId WHERE u.Email=@Email AND p.TokenHash<>@Raw AND LEN(p.TokenHash)=64 AND DATEDIFF(SECOND,p.CreatedAt,p.ExpiresAt) BETWEEN 1798 AND 1802;'
    $q.Parameters.AddWithValue('@Email',$mail)|Out-Null; $q.Parameters.AddWithValue('@Raw',$token)|Out-Null
    if([int]$q.ExecuteScalar() -ne 1){throw 'Database did not persist a masked 30-minute token'}
    Call POST '/api/auth/reset-password' @{token=$token;password=$updated} 204 | Out-Null
    Call POST '/api/auth/reset-password' @{token=$token;password=$password} 400 | Out-Null
    Call POST '/api/auth/login' @{email=$mail;password=$password} 401 | Out-Null
    Call GET '/api/auth/me' $null 401 $first.token | Out-Null
    Call POST '/api/auth/refresh' @{refreshToken=$first.refreshToken} 401 | Out-Null
    $last=Call POST '/api/auth/login' @{email=$mail;password=$updated} 200
    Call GET '/api/auth/me' $null 200 $last.token | Out-Null
    'PASS: welcome email, generic forgot response, 30-minute hashed link, single use, old password/access/refresh rejected, new password works.'
} finally {
    $q=$db.CreateCommand(); $q.CommandText='DECLARE @id int=(SELECT UserId FROM dbo.Users WHERE Email=@Email); DELETE dbo.PasswordResetTokens WHERE UserId=@id; DELETE dbo.RefreshTokens WHERE UserId=@id; DELETE dbo.Applicants WHERE UserId=@id; DELETE dbo.Users WHERE UserId=@id;'
    $q.Parameters.AddWithValue('@Email',$mail)|Out-Null
    $q.ExecuteNonQuery()|Out-Null
    $db.Dispose()
    foreach($message in (Messages)){Invoke-WebRequest -Method DELETE -Uri "$Mailbox/api/v1/messages/$($message.ID)" -UseBasicParsing -TimeoutSec 8 | Out-Null}
}

