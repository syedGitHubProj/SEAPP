# Putting SellEase live for Al Badar (albadar.selease.com)

This guide is for the owner. You do every step yourself: Claude never sees your passwords, keys or tokens.
Allow about an hour and a half. Many steps are the same as staging, so `STAGING.md` is linked where they repeat.

**What you'll end up with:**
- SellEase at **https://albadar.selease.com** on its own **production Droplet**, kept separate from staging.
- Its own database, and its own private Spaces bucket for photos and backups.
- A **database backup every night at 2:30 am** (Karachi time). Each one is kept 7 days on the Droplet and 31 days in Spaces, plus one per month kept for good.
- An email to you if the site goes down or a nightly backup doesn't happen.
- Your GitHub buttons: **Deploy** and **Migrate database**, now with `albadar` as a choice. **Staging tools** never works on production.

**Names used below:**

| Thing | Name |
|---|---|
| Stack, which is also the GitHub environment and the folder | `albadar` |
| Address | `albadar.selease.com` |
| Droplet | `albadar-selease-prod` |
| Spaces bucket | `albadar-selease-prod` |
| Folder on the Droplet | `/opt/sellease/albadar` |

In the commands, replace `203.0.113.20` with the **production Droplet's IP address**, and `farooq` with your own username on that Droplet.

---

## Step 1: Create the production Droplet

Follow **STAGING.md, Step 0**, from 0a to 0d, with these differences:

| Setting | Production choice | Why |
|---|---|---|
| **Region** | The same as staging: Bangalore (BLR1) or Singapore (SGP1) | Close to Pakistan. |
| **Size** | **Basic → Regular → 2 GB RAM / 1 CPU / 50 GB SSD** (about US$12/month) | Plenty for one showroom: about 3 Sale Orders and 9 factory orders a day is a very light load. When a second client goes on this Droplet, resize it to 4 GB in DigitalOcean (**Resize → CPU and RAM only**). That takes a few minutes of downtime. |
| **Backups** | **Turn on weekly backups** (adds about US$2.40/month) | A copy of the whole server. The nightly database backups below are the main safety net, and this is a second one. |
| **Hostname** | `albadar-selease-prod` | |
| **Firewall (0c)** | Reuse the `selease-web` firewall: open it, go to **Droplets → Add Droplets**, and choose `albadar-selease-prod`. | Same rules: only web and SSH. |

Then sign in as your own user:

```bash
ssh farooq@203.0.113.20
```

**Add 2 GB of swap.** This is spare memory on disk, so a busy moment can't crash the 2 GB Droplet. Run it once:

```bash
sudo fallocate -l 2G /swapfile && sudo chmod 600 /swapfile && sudo mkswap /swapfile && sudo swapon /swapfile && echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab
```

Check it. The **Swap** line should show about 2.0Gi:

```bash
free -h
```

## Step 2: Point the address at the production Droplet (DNS)

Where `selease.com`'s DNS is managed, add:

| Type | Name | Value | TTL |
|---|---|---|---|
| A | `albadar` | the production Droplet's IP | 300 |

After a few minutes, check from your Mac. It should print the production IP:

```bash
dig +short albadar.selease.com
```

## Step 3: A private Spaces bucket for production

Production gets **its own bucket and its own key**, so the staging key can never read live customer photos or backups.

1. In DigitalOcean go to **Spaces Object Storage → Create Bucket**.
   - Use the same region as the Droplet.
   - Name it `albadar-selease-prod`. (For each later client use `<client>-selease-prod`, so every bucket shows whose it is.)
   - Keep file listing **restricted**.
2. Go to **Spaces Object Storage → Access Keys → Create Access Key**.
   - Give it access to **`albadar-selease-prod` only** (read/write/delete).
   - Copy the **Access Key** and **Secret Key** for Step 5. The secret is shown only once.

Your existing Spaces plan (US$5/month for 250 GB) covers this bucket as well, at no extra cost.

## Step 4: A deploy user and key for GitHub (production's own)

Production gets its own key. That way, a staging key can never update production.

**On your Mac:**

```bash
ssh-keygen -t ed25519 -f ~/.ssh/sellease_deploy_prod -N "" -C "github-deploy-sellease-prod"
```

```bash
cat ~/.ssh/sellease_deploy_prod.pub
```

**On the production Droplet.** In the third command, replace the quoted text with the line you just printed:

```bash
sudo adduser --disabled-password --gecos "" deploy
```

```bash
sudo usermod -aG docker deploy
```

```bash
sudo mkdir -p /home/deploy/.ssh && echo "PASTE-THE-.pub-LINE-HERE" | sudo tee /home/deploy/.ssh/authorized_keys && sudo chown -R deploy:deploy /home/deploy/.ssh && sudo chmod 700 /home/deploy/.ssh && sudo chmod 600 /home/deploy/.ssh/authorized_keys
```

```bash
sudo mkdir -p /opt/caddy/sites /opt/sellease/albadar && sudo chown -R deploy:deploy /opt/caddy /opt/sellease
```

## Step 5: Put the server files in place

**On your Mac**, from the SEAPP folder. This also makes the site file for `albadar.selease.com`:

```bash
cd ~/myDesk/SEAPP && sed 's/abc-staging/albadar/g' deploy/caddy/sites/sellease.caddy.example > /tmp/albadar.caddy && scp deploy/caddy/docker-compose.yml deploy/caddy/Caddyfile /tmp/albadar.caddy farooq@203.0.113.20:/tmp/ && scp deploy/app/.env.example farooq@203.0.113.20:/tmp/sellease.env
```

**On the production Droplet:**

```bash
sudo mv /tmp/docker-compose.yml /tmp/Caddyfile /opt/caddy/ && sudo mv /tmp/albadar.caddy /opt/caddy/sites/ && sudo mv /tmp/sellease.env /opt/sellease/albadar/.env && sudo chown -R deploy:deploy /opt/caddy /opt/sellease && sudo chmod 600 /opt/sellease/albadar/.env
```

Check the site file names the right address. It should print `albadar.selease.com {`:

```bash
grep selease.com /opt/caddy/sites/albadar.caddy
```

Make a **new** database password (don't reuse staging's) and copy it:

```bash
openssl rand -hex 24
```

Open the settings file:

```bash
sudo -u deploy nano /opt/sellease/albadar/.env
```

Set these values. **The first two matter most:**

- `STACK=albadar`
- `APP_ENVIRONMENT=Production`. This keeps the demo-data and wipe tools from ever running here.
- `POSTGRES_PASSWORD=`: the password you just made.
- `SPACES_ENDPOINT=`: your region, for example `https://sgp1.digitaloceanspaces.com`.
- `SPACES_BUCKET=albadar-selease-prod`
- `SPACES_KEY=` and `SPACES_SECRET=`: the production keys from Step 3.
- Leave `PHOTOS_STORE=S3` and `IMAGE_OWNER=syedgithubproj` as they are.
- Leave `BACKUP_PING_URL=` empty for now. You'll fill it in at Step 10.

Save with **Ctrl + O**, then **Enter**, and exit with **Ctrl + X**.

**Keep a copy of this `.env`'s values somewhere safe**, for example your password manager. They make rebuilding the server quicker.

## Step 6: Start Caddy

```bash
cd /opt/caddy && sudo -u deploy docker compose up -d
```

## Step 7: Give GitHub the production server details

On your Mac:

```bash
ssh-keyscan -t ed25519 203.0.113.20
```

On GitHub, open SEAPP → **Settings → Environments → New environment** and name it **`albadar`**.

**Add environment secret**, four times:

| Secret name | Value |
|---|---|
| `SERVER_HOST` | the production Droplet's IP |
| `SERVER_USER` | `deploy` |
| `SERVER_SSH_KEY` | everything printed by `cat ~/.ssh/sellease_deploy_prod`, including the BEGIN and END lines |
| `SERVER_KNOWN_HOSTS` | the line(s) printed by `ssh-keyscan` above |

**Two extra safety settings** on the same page (recommended):

- **Required reviewers:** tick it and add yourself. Every Deploy or Migrate to `albadar` then waits for you to click **Approve**, so choosing the wrong stack by mistake can't change production.
- **Deployment branches and tags:** choose **Selected branches and tags**, then add `main`.

## Step 8: Deploy and set up the database

Go to GitHub → **Actions**. Choose **`albadar`** each time:

1. **Deploy**: about 5–10 minutes the first time. If you set up a required reviewer, click **Review deployments → Approve**.
2. **Migrate database**: creates the tables and the basics.

**Don't** run Staging tools: production starts empty, ready for Al Badar's real data.

## Step 9: Your Admin account and the business details

On the production Droplet:

```bash
sudo -u deploy /opt/sellease/albadar/sellease.sh create-admin farooq "Your Full Name"
```

Use a **strong password that's different from staging's**. If you ever forget it:

```bash
sudo -u deploy /opt/sellease/albadar/sellease.sh reset-password farooq
```

Then open **https://albadar.selease.com**, sign in, and go to **Settings**:

- **Business name:** Al Badar's name as it should appear on screens and invoices. A new database starts as "ABC Furniture", so change this first.
- Address, phone and the invoice footer note.
- Check the currency shows PKR / Rs.

Then use **Staff → Add staff member** for each person. Use **Add to staff** in the "Sign-ins with no staff record" box to add yourself.

## Step 10: Nightly backups

**First, one backup by hand**, to check it works:

```bash
sudo -u deploy /opt/sellease/albadar/sellease.sh backup
```

It should say `Saved backups/albadar-….dump`, then `Copied to Spaces: albadar-selease-prod/backups/albadar/daily-….dump`.
If it shows an error instead, check the Spaces lines in `.env` (Step 5).

**Then schedule it for every night.** Open the deploy user's schedule:

```bash
sudo crontab -u deploy -e
```

If it asks which editor to use, choose `nano` (usually `1`). Add this line at the bottom, then save and exit (**Ctrl + O**, **Enter**, **Ctrl + X**):

```
30 21 * * * /opt/sellease/albadar/sellease.sh backup >> /opt/sellease/albadar/backups/backup.log 2>&1
```

> The Droplet's clock runs on UTC, so 21:30 there is **2:30 am in Karachi**.

**Get an email if a night's backup doesn't happen** (free):

1. Sign up at https://healthchecks.io.
2. Add a check named `albadar backup`. Set **Period 1 day** and **Grace 2 hours**.
3. Copy its ping address (it starts `https://hc-ping.com/`).
4. Open the settings file and paste it after `BACKUP_PING_URL=`:
   ```bash
   sudo -u deploy nano /opt/sellease/albadar/.env
   ```
5. Run one backup by hand again (the command at the top of this step). The check on healthchecks.io should turn green.

### Practise a restore once, before real data goes in

This proves the backups can actually be put back. Do it now, while the database is still nearly empty.

1. Make a small change in the app, for example add a factory named `Restore test`.
2. List the backups and note the newest `daily-….dump` name:
   ```bash
   sudo -u deploy /opt/sellease/albadar/sellease.sh backups
   ```
3. Put it back. Replace `daily-05.dump` with the name you noted:
   ```bash
   sudo -u deploy /opt/sellease/albadar/sellease.sh restore daily-05.dump
   ```
4. It asks you to type **`RESTORE albadar`**. Before restoring, it saves what's there now, as `…-before-restore.dump`.
5. Refresh the app. The `Restore test` factory should be gone, because the backup was taken before you added it.

## Step 11: Get an email if the site goes down (free)

1. Sign up at https://uptimerobot.com.
2. **Add New Monitor** and choose **HTTP(s)**.
   - URL: `https://albadar.selease.com/health`
   - Every 5 minutes.
   - Alert you by email.
3. The health check only says "ok" when the app **and** its database are both working, so either one failing sends you an email.

---

## Every time there's an update

**Always staging first, then production:**

1. Push the update: `git push origin main`.
2. **Deploy**, then **Migrate database**, both on **`abc-staging`**. Check the change there.
3. **Deploy** on **`albadar`**. Then run **Migrate database** on `albadar`, but only if Claude says the update changes the database. Migrate always saves a copy of the database first (`backups/…-before-migrate.dump`).

Do production updates **after showroom hours**, so nobody is in the middle of a Sale Order.

## If something goes wrong

- **What's running:**
  ```bash
  sudo -u deploy /opt/sellease/albadar/sellease.sh status
  ```
- **Recent app messages:**
  ```bash
  sudo -u deploy /opt/sellease/albadar/sellease.sh logs
  ```
- **The backup log:**
  ```bash
  tail -20 /opt/sellease/albadar/backups/backup.log
  ```
- **Data went wrong and you need yesterday's copy:**
  1. List the backups with `sellease.sh backups`.
  2. Restore with `sellease.sh restore daily-DD.dump`, as in "Practise a restore".
  3. Everything entered after that backup is lost, so note what to re-enter first.
- **The whole Droplet is lost:**
  1. Make a new one with Steps 1–8.
  2. Then run:
     ```bash
     sudo -u deploy /opt/sellease/albadar/sellease.sh restore daily-DD.dump
     ```
     It downloads the backup from Spaces. Photos are in Spaces already.
- **A workflow failed:** open it on GitHub, click the red step, and send Claude the error text. **Remove any password or key first.**
