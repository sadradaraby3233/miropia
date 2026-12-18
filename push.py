import os
import subprocess
import sys

# Get the directory where this script is located
script_dir = os.path.dirname(os.path.abspath(__file__))
os.chdir(script_dir)

print(f"Working directory: {os.getcwd()}\n")

# Add all changes (everything, respecting .gitignore)
print("Adding all changes (respecting .gitignore)...")
result = subprocess.run(["git", "add", "."], capture_output=True, text=True)

if result.returncode != 0:
    print(f"Error adding files: {result.stderr}")
    input("Press Enter to exit...")
    sys.exit(1)

# Check if there's anything to commit
status = subprocess.run(["git", "status", "--porcelain"], capture_output=True, text=True)

if not status.stdout.strip():
    print("No changes to commit! Everything is up to date.")
    input("Press Enter to exit...")
    sys.exit(0)

# Show what's being committed
print("Changes to be committed:")
print("-" * 50)
print(status.stdout)
print("-" * 50)

# Ask for commit message
print("\n" + "="*50)
print("Enter your commit description:")
print("="*50)
commit_msg = input("> ").strip()

if not commit_msg:
    print("ERROR: Commit message cannot be empty!")
    input("Press Enter to exit...")
    sys.exit(1)

# Commit
print(f"\nCommitting with message: {commit_msg}")
result = subprocess.run(["git", "commit", "-m", commit_msg], capture_output=True, text=True)

if result.returncode != 0:
    print(f"Error committing: {result.stderr}")
    input("Press Enter to exit...")
    sys.exit(1)

print(result.stdout)

# Push
print("\nPushing to GitHub...")
result = subprocess.run(["git", "push"], capture_output=True, text=True)

if result.returncode != 0:
    print(f"Error pushing: {result.stderr}")
    input("Press Enter to exit...")
    sys.exit(1)

print(result.stdout)
print("\n" + "="*50)
print("✅ DONE! All changes pushed successfully!")
print("="*50)

input("\nPress Enter to exit...")